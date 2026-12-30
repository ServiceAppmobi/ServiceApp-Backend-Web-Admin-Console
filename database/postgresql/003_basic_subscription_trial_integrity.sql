-- Basic subscription/trial integrity for the dedicated Portal PostgreSQL database only.
-- Never apply to the mobile RDS database. Requires migration-owner approval.
BEGIN;

ALTER TABLE portal.billing_profiles
    ADD COLUMN IF NOT EXISTS tenant_created_at timestamptz;

-- Existing billing profiles are deliberately left NULL: billing_profiles.created_at
-- is not proof of the authoritative Dynamics tenant creation timestamp. A controlled
-- one-time backfill from Dynamics is permitted; after that, the timestamp is immutable.
ALTER TABLE portal.billing_profiles
    ADD CONSTRAINT ck_billing_profiles_trial_anchor
    CHECK (
        (tenant_created_at IS NULL AND trial_started_at IS NULL AND trial_ends_at IS NULL) OR
        (
            tenant_created_at IS NOT NULL AND
            trial_started_at = tenant_created_at AND
            trial_ends_at = tenant_created_at + interval '30 days'
        )
    );

CREATE OR REPLACE FUNCTION portal.enforce_basic_trial_anchor()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF TG_OP = 'INSERT' AND NEW.tenant_created_at IS NULL THEN
        RAISE EXCEPTION 'tenant_created_at must be supplied from the authoritative Dynamics tenant record';
    END IF;

    IF TG_OP = 'UPDATE' AND OLD.tenant_created_at IS NOT NULL
       AND OLD.tenant_created_at IS DISTINCT FROM NEW.tenant_created_at THEN
        RAISE EXCEPTION 'tenant_created_at is immutable';
    END IF;

    IF NEW.tenant_created_at IS NULL THEN
        IF NEW.trial_started_at IS NOT NULL OR NEW.trial_ends_at IS NOT NULL THEN
            RAISE EXCEPTION 'A Basic trial cannot exist without the authoritative tenant creation timestamp';
        END IF;
    ELSIF NEW.trial_started_at IS DISTINCT FROM NEW.tenant_created_at
       OR NEW.trial_ends_at IS DISTINCT FROM NEW.tenant_created_at + interval '30 days' THEN
        RAISE EXCEPTION 'Basic trial must start at tenant creation and end exactly 30 days later';
    END IF;

    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS trg_billing_profiles_trial_anchor ON portal.billing_profiles;
CREATE TRIGGER trg_billing_profiles_trial_anchor
    BEFORE INSERT OR UPDATE OF tenant_created_at, trial_started_at, trial_ends_at
    ON portal.billing_profiles
    FOR EACH ROW
    EXECUTE FUNCTION portal.enforce_basic_trial_anchor();

CREATE TABLE IF NOT EXISTS portal.subscription_audit_events
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES portal.billing_profiles(tenant_id),
    event_type varchar(80) NOT NULL,
    actor_subject varchar(200),
    source_system varchar(40) NOT NULL,
    idempotency_key varchar(160) NOT NULL,
    occurred_at timestamptz NOT NULL,
    payload jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_subscription_audit_tenant_idempotency UNIQUE (tenant_id, idempotency_key)
);

CREATE INDEX IF NOT EXISTS ix_subscription_audit_tenant_time
    ON portal.subscription_audit_events (tenant_id, occurred_at DESC);

CREATE OR REPLACE FUNCTION portal.prevent_subscription_audit_mutation()
RETURNS trigger
LANGUAGE plpgsql
AS $
BEGIN
    RAISE EXCEPTION 'subscription_audit_events is append-only';
END;
$;

DROP TRIGGER IF EXISTS trg_subscription_audit_append_only ON portal.subscription_audit_events;
CREATE TRIGGER trg_subscription_audit_append_only
    BEFORE UPDATE OR DELETE ON portal.subscription_audit_events
    FOR EACH ROW
    EXECUTE FUNCTION portal.prevent_subscription_audit_mutation();

ALTER TABLE portal.subscription_audit_events ENABLE ROW LEVEL SECURITY;
ALTER TABLE portal.subscription_audit_events FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS subscription_audit_tenant_isolation ON portal.subscription_audit_events;
CREATE POLICY subscription_audit_tenant_isolation ON portal.subscription_audit_events
    USING (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid);

COMMENT ON COLUMN portal.billing_profiles.tenant_created_at IS
    'Immutable creation timestamp from the authoritative Dynamics tenant record; anchors the 30-day Basic trial.';
COMMENT ON TABLE portal.subscription_audit_events IS
    'Append-only tenant-scoped audit history for Portal subscription and entitlement lifecycle events.';

COMMIT;
