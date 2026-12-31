-- Portal archive storage billing: first 1 decimal GB included per community.
-- Apply only to the dedicated Portal PostgreSQL database after ownership and
-- migration approval. Never run against the mobile database.
BEGIN;

ALTER TABLE portal.billing_profiles
    ADD COLUMN IF NOT EXISTS storage_included_bytes bigint NOT NULL DEFAULT 1000000000;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM pg_constraint
        WHERE conname = 'ck_billing_profiles_storage_included_bytes'
          AND conrelid = 'portal.billing_profiles'::regclass
    ) THEN
        ALTER TABLE portal.billing_profiles
            ADD CONSTRAINT ck_billing_profiles_storage_included_bytes
            CHECK (storage_included_bytes = 1000000000);
    END IF;
END $$;

CREATE TABLE IF NOT EXISTS portal.storage_usage_snapshots
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES portal.billing_profiles(tenant_id),
    period_start date NOT NULL,
    period_end date NOT NULL,
    measured_bytes bigint NOT NULL,
    included_bytes bigint NOT NULL DEFAULT 1000000000,
    billable_extra_gb integer NOT NULL DEFAULT 0,
    currency_code char(3) NOT NULL,
    monthly_price_lookup_key varchar(200),
    stripe_subscription_item_id varchar(100),
    stripe_invoice_id varchar(100),
    billed_amount numeric(20,6) NOT NULL DEFAULT 0,
    snapshot_at timestamptz NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_storage_snapshot_period CHECK (period_end > period_start),
    CONSTRAINT ck_storage_snapshot_bytes CHECK (
        measured_bytes >= 0 AND included_bytes = 1000000000 AND billable_extra_gb >= 0
    ),
    CONSTRAINT ck_storage_snapshot_amount CHECK (billed_amount >= 0),
    CONSTRAINT uq_storage_snapshot_tenant_period UNIQUE (tenant_id, period_start, period_end)
);

ALTER TABLE portal.storage_usage_snapshots ENABLE ROW LEVEL SECURITY;
ALTER TABLE portal.storage_usage_snapshots FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS storage_usage_snapshots_tenant_isolation ON portal.storage_usage_snapshots;
CREATE POLICY storage_usage_snapshots_tenant_isolation ON portal.storage_usage_snapshots
    USING (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid);

CREATE INDEX IF NOT EXISTS ix_storage_usage_snapshots_tenant_period
    ON portal.storage_usage_snapshots (tenant_id, period_start, period_end);

COMMENT ON TABLE portal.storage_usage_snapshots IS
    'Monthly storage measurement per community. First 1 decimal GB is included regardless of units or residents; each started additional GB is billable for the month.';

COMMIT;
