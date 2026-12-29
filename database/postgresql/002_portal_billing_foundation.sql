-- Property Manager billing foundation.
-- This migration is for the dedicated Portal PostgreSQL database only.
-- Do not run against the mobile database or any shared production database.
-- Apply only after database ownership, runtime role and migration approval are confirmed.
BEGIN;

CREATE SCHEMA IF NOT EXISTS portal;

CREATE TABLE IF NOT EXISTS portal.billing_profiles
(
    tenant_id uuid PRIMARY KEY,
    stripe_customer_id varchar(80) UNIQUE,
    country_code char(2) NOT NULL,
    currency_code char(3) NOT NULL,
    billing_timezone varchar(80) NOT NULL,
    package_code varchar(20) NOT NULL,
    billable_unit_count integer NOT NULL,
    catalog_version varchar(40) NOT NULL,
    billing_status varchar(24) NOT NULL DEFAULT 'pending',
    trial_started_at timestamptz,
    trial_ends_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_billing_profiles_country CHECK (country_code = upper(country_code)),
    CONSTRAINT ck_billing_profiles_currency CHECK (currency_code = upper(currency_code)),
    CONSTRAINT ck_billing_profiles_package CHECK (package_code IN ('basic', 'pro', 'enterprise')),
    CONSTRAINT ck_billing_profiles_units CHECK (billable_unit_count >= 0),
    CONSTRAINT ck_billing_profiles_status CHECK (billing_status IN ('pending', 'trialing', 'active', 'past_due', 'suspended', 'cancelled')),
    CONSTRAINT ck_billing_profiles_trial CHECK (trial_ends_at IS NULL OR trial_started_at IS NOT NULL AND trial_ends_at > trial_started_at)
);

CREATE TABLE IF NOT EXISTS portal.billing_subscriptions
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES portal.billing_profiles(tenant_id),
    stripe_subscription_id varchar(80) NOT NULL UNIQUE,
    stripe_customer_id varchar(80) NOT NULL,
    package_code varchar(20) NOT NULL,
    currency_code char(3) NOT NULL,
    subscription_status varchar(24) NOT NULL,
    period_start timestamptz,
    period_end timestamptz,
    cancel_at_period_end boolean NOT NULL DEFAULT false,
    catalog_version varchar(40) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_billing_subscriptions_package CHECK (package_code IN ('basic', 'pro', 'enterprise')),
    CONSTRAINT ck_billing_subscriptions_status CHECK (subscription_status IN ('incomplete', 'incomplete_expired', 'trialing', 'active', 'past_due', 'canceled', 'unpaid', 'paused')),
    CONSTRAINT ck_billing_subscriptions_period CHECK (period_end IS NULL OR period_start IS NULL OR period_end > period_start),
    CONSTRAINT uq_billing_subscriptions_tenant_id UNIQUE (tenant_id, id)
);

CREATE INDEX IF NOT EXISTS ix_billing_subscriptions_tenant_status
    ON portal.billing_subscriptions (tenant_id, subscription_status, created_at DESC);

CREATE TABLE IF NOT EXISTS portal.usage_ledger
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES portal.billing_profiles(tenant_id),
    operation_id varchar(120) NOT NULL,
    idempotency_key varchar(160) NOT NULL,
    usage_type varchar(40) NOT NULL,
    source_type varchar(20) NOT NULL,
    provider varchar(40),
    provider_event_id varchar(160),
    provider_message_id varchar(160),
    provider_status varchar(40),
    delivery_status varchar(24) NOT NULL,
    quantity numeric(20,6) NOT NULL,
    unit_code varchar(24) NOT NULL,
    included_quantity numeric(20,6) NOT NULL DEFAULT 0,
    billable_quantity numeric(20,6) NOT NULL DEFAULT 0,
    actual_cost numeric(20,6),
    cost_currency char(3),
    billable_amount numeric(20,6) NOT NULL DEFAULT 0,
    billable_currency char(3) NOT NULL,
    pricing_version varchar(40) NOT NULL,
    price_lookup_key varchar(200),
    stripe_meter_event_id varchar(100),
    stripe_invoice_id varchar(100),
    occurred_at timestamptz NOT NULL,
    accepted_at timestamptz,
    delivered_at timestamptz,
    failed_at timestamptz,
    billing_period_start date NOT NULL,
    billing_period_end date NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_usage_ledger_type CHECK (usage_type IN ('sms_segment', 'whatsapp_message', 'manual_inapp_delivery', 'email_delivery', 'archive_bytes_overage')),
    CONSTRAINT ck_usage_ledger_source CHECK (source_type IN ('manual', 'system', 'storage_snapshot')),
    CONSTRAINT ck_usage_ledger_status CHECK (delivery_status IN ('recorded', 'accepted', 'delivered', 'failed', 'undelivered', 'reconciled')),
    CONSTRAINT ck_usage_ledger_quantity CHECK (quantity >= 0 AND included_quantity >= 0 AND billable_quantity >= 0),
    CONSTRAINT ck_usage_ledger_amounts CHECK (billable_amount >= 0 AND (actual_cost IS NULL OR actual_cost >= 0)),
    CONSTRAINT ck_usage_ledger_period CHECK (billing_period_end > billing_period_start),
    CONSTRAINT uq_usage_ledger_idempotency UNIQUE (tenant_id, idempotency_key, usage_type)
);

CREATE INDEX IF NOT EXISTS ix_usage_ledger_tenant_period
    ON portal.usage_ledger (tenant_id, billing_period_start, billing_period_end, usage_type);
CREATE INDEX IF NOT EXISTS ix_usage_ledger_tenant_delivery
    ON portal.usage_ledger (tenant_id, delivery_status, occurred_at DESC);
CREATE UNIQUE INDEX IF NOT EXISTS uq_usage_ledger_provider_event
    ON portal.usage_ledger (provider, provider_event_id, usage_type)
    WHERE provider_event_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS portal.billing_period_closes
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL REFERENCES portal.billing_profiles(tenant_id),
    period_start date NOT NULL,
    period_end date NOT NULL,
    currency_code char(3) NOT NULL,
    close_status varchar(20) NOT NULL DEFAULT 'open',
    package_amount numeric(20,6) NOT NULL DEFAULT 0,
    unit_amount numeric(20,6) NOT NULL DEFAULT 0,
    discount_amount numeric(20,6) NOT NULL DEFAULT 0,
    storage_overage_amount numeric(20,6) NOT NULL DEFAULT 0,
    sms_amount numeric(20,6) NOT NULL DEFAULT 0,
    whatsapp_amount numeric(20,6) NOT NULL DEFAULT 0,
    manual_inapp_amount numeric(20,6) NOT NULL DEFAULT 0,
    total_amount numeric(20,6) NOT NULL DEFAULT 0,
    stripe_invoice_id varchar(100) UNIQUE,
    reconciled_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_billing_period_close_status CHECK (close_status IN ('open', 'closing', 'invoiced', 'paid', 'failed', 'reconciled')),
    CONSTRAINT ck_billing_period_dates CHECK (period_end > period_start),
    CONSTRAINT ck_billing_period_amounts CHECK (
        package_amount >= 0 AND unit_amount >= 0 AND discount_amount >= 0 AND
        storage_overage_amount >= 0 AND sms_amount >= 0 AND whatsapp_amount >= 0 AND
        manual_inapp_amount >= 0 AND total_amount >= 0
    ),
    CONSTRAINT uq_billing_period_tenant_period UNIQUE (tenant_id, period_start, period_end)
);

CREATE TABLE IF NOT EXISTS portal.stripe_webhook_inbox
(
    stripe_event_id varchar(100) PRIMARY KEY,
    event_type varchar(120) NOT NULL,
    stripe_object_id varchar(100),
    tenant_id uuid,
    processing_status varchar(20) NOT NULL DEFAULT 'received',
    attempt_count integer NOT NULL DEFAULT 0,
    received_at timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    last_error_code varchar(100),
    CONSTRAINT ck_stripe_webhook_status CHECK (processing_status IN ('received', 'processing', 'processed', 'retry', 'dead_letter')),
    CONSTRAINT ck_stripe_webhook_attempts CHECK (attempt_count >= 0)
);

CREATE INDEX IF NOT EXISTS ix_stripe_webhook_inbox_status
    ON portal.stripe_webhook_inbox (processing_status, received_at);

-- Tenant tables: fail closed unless a trusted server transaction sets portal.tenant_id
-- after authenticating the actor and resolving CRM membership.
ALTER TABLE portal.billing_profiles ENABLE ROW LEVEL SECURITY;
ALTER TABLE portal.billing_profiles FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS billing_profiles_tenant_isolation ON portal.billing_profiles;
CREATE POLICY billing_profiles_tenant_isolation ON portal.billing_profiles
    USING (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid);

ALTER TABLE portal.billing_subscriptions ENABLE ROW LEVEL SECURITY;
ALTER TABLE portal.billing_subscriptions FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS billing_subscriptions_tenant_isolation ON portal.billing_subscriptions;
CREATE POLICY billing_subscriptions_tenant_isolation ON portal.billing_subscriptions
    USING (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid);

ALTER TABLE portal.usage_ledger ENABLE ROW LEVEL SECURITY;
ALTER TABLE portal.usage_ledger FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS usage_ledger_tenant_isolation ON portal.usage_ledger;
CREATE POLICY usage_ledger_tenant_isolation ON portal.usage_ledger
    USING (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid);

ALTER TABLE portal.billing_period_closes ENABLE ROW LEVEL SECURITY;
ALTER TABLE portal.billing_period_closes FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS billing_period_closes_tenant_isolation ON portal.billing_period_closes;
CREATE POLICY billing_period_closes_tenant_isolation ON portal.billing_period_closes
    USING (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid);

-- Webhook inbox is internal-only. Only the separately provisioned worker DB role may access it.
-- Provision this role out-of-band; do not grant it to the Portal/API runtime role.
ALTER TABLE portal.stripe_webhook_inbox ENABLE ROW LEVEL SECURITY;
ALTER TABLE portal.stripe_webhook_inbox FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS stripe_webhook_worker_only ON portal.stripe_webhook_inbox;
CREATE POLICY stripe_webhook_worker_only ON portal.stripe_webhook_inbox
    USING (current_user = 'portal_billing_worker')
    WITH CHECK (current_user = 'portal_billing_worker');

COMMENT ON TABLE portal.billing_profiles IS
    'One commercial billing profile per community/HOA tenant. Country, currency, package and quantity are server-resolved.';
COMMENT ON TABLE portal.billing_subscriptions IS
    'Stripe subscription history per community. Stripe status is mirrored; tenant entitlements remain enforced by the Portal.';
COMMENT ON TABLE portal.usage_ledger IS
    'Immutable source of truth for measured Portal usage, provider evidence, included allowances and billable quantities.';
COMMENT ON TABLE portal.billing_period_closes IS
    'Idempotent monthly close and itemized invoice reconciliation per community and billing period.';
COMMENT ON TABLE portal.stripe_webhook_inbox IS
    'Internal idempotent Stripe webhook inbox. Store event/object identifiers and processing state, not raw card/payment payloads.';

-- Runtime/migration requirements:
-- 1. Apply only to the dedicated Portal PostgreSQL database after infrastructure approval.
-- 2. Use a migration owner separate from the application role.
-- 3. Application roles must not own these tables and must not have BYPASSRLS.
-- 4. Set portal.tenant_id transaction-locally only after server-side tenant authorization.
-- 5. A separate restricted worker role must process stripe_webhook_inbox; do not grant tenant-facing access.
-- 6. Provision a dedicated non-owner role named portal_billing_worker and grant only the required inbox privileges; do not grant it to the Portal/API runtime role.\n-- 7. Do not send Stripe meter events until the usage ledger transaction is committed and reconciled.
COMMIT;
