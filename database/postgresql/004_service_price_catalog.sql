-- Daily provider pricing snapshots and controlled local service-price catalogue.
-- Portal-only. Never execute against the mobile SQL Server database.
-- The sync worker may append provider snapshots; only an approved pricing workflow
-- may move a price from draft -> approved -> published. No Stripe writes occur here.
BEGIN;

CREATE SCHEMA IF NOT EXISTS portal;

CREATE TABLE IF NOT EXISTS portal.provider_pricing_sync_runs
(
    id uuid PRIMARY KEY,
    provider_code varchar(40) NOT NULL,
    product_code varchar(60) NOT NULL,
    source_url text NOT NULL,
    source_sha256 char(64) NOT NULL,
    source_currency char(3),
    row_count integer NOT NULL DEFAULT 0,
    sync_status varchar(20) NOT NULL,
    error_code varchar(80),
    error_detail varchar(500),
    started_at timestamptz NOT NULL DEFAULT now(),
    completed_at timestamptz,
    CONSTRAINT ck_provider_pricing_sync_status
        CHECK (sync_status IN ('running', 'succeeded', 'failed', 'duplicate')),
    CONSTRAINT ck_provider_pricing_sync_rows CHECK (row_count >= 0),
    CONSTRAINT uq_provider_pricing_source_hash
        UNIQUE (provider_code, product_code, source_sha256)
);

CREATE INDEX IF NOT EXISTS ix_provider_pricing_sync_latest
    ON portal.provider_pricing_sync_runs (provider_code, product_code, started_at DESC);

CREATE TABLE IF NOT EXISTS portal.provider_rate_snapshot_items
(
    id bigserial PRIMARY KEY,
    sync_run_id uuid NOT NULL REFERENCES portal.provider_pricing_sync_runs(id) ON DELETE CASCADE,
    source_row_number integer NOT NULL,
    country_code char(2) NOT NULL,
    country_name varchar(120) NOT NULL,
    currency_code char(3) NOT NULL,
    service_code varchar(40) NOT NULL,
    rate_type varchar(40) NOT NULL,
    number_type varchar(40),
    carrier_name varchar(160),
    mcc varchar(8),
    mnc varchar(8),
    unit_code varchar(24) NOT NULL,
    provider_unit_cost numeric(20,8) NOT NULL,
    raw_record jsonb NOT NULL,
    captured_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_provider_rate_country CHECK (country_code = upper(country_code)),
    CONSTRAINT ck_provider_rate_currency CHECK (currency_code = upper(currency_code)),
    CONSTRAINT ck_provider_rate_cost CHECK (provider_unit_cost >= 0),
    CONSTRAINT uq_provider_rate_source_row UNIQUE (sync_run_id, source_row_number)
);

CREATE INDEX IF NOT EXISTS ix_provider_rate_country_service
    ON portal.provider_rate_snapshot_items
       (country_code, service_code, rate_type, number_type, captured_at DESC);

CREATE TABLE IF NOT EXISTS portal.provider_fx_rate_snapshots
(
    id uuid PRIMARY KEY,
    provider_code varchar(40) NOT NULL,
    base_currency char(3) NOT NULL,
    quote_currency char(3) NOT NULL,
    rate numeric(24,12) NOT NULL,
    rate_date date NOT NULL,
    fetched_at timestamptz NOT NULL DEFAULT now(),
    source_uri text NOT NULL,
    CONSTRAINT ck_provider_fx_currency CHECK (
        base_currency = upper(base_currency) AND quote_currency = upper(quote_currency)
    ),
    CONSTRAINT ck_provider_fx_rate CHECK (rate > 0),
    CONSTRAINT uq_provider_fx_rate UNIQUE (provider_code, base_currency, quote_currency, rate_date)
);

CREATE INDEX IF NOT EXISTS ix_provider_fx_latest
    ON portal.provider_fx_rate_snapshots (base_currency, quote_currency, rate_date DESC);

CREATE TABLE IF NOT EXISTS portal.service_price_catalog
(
    id uuid PRIMARY KEY,
    country_code char(2) NOT NULL,
    service_code varchar(60) NOT NULL,
    display_name varchar(160) NOT NULL,
    rate_category varchar(60) NOT NULL DEFAULT '',
    billing_unit varchar(32) NOT NULL,
    currency_code char(3) NOT NULL,
    provider_currency_code char(3) NOT NULL,
    fx_rate_date date,
    stripe_product_id varchar(80),
    stripe_price_id varchar(80),
    cost_completeness_status varchar(20) NOT NULL DEFAULT 'incomplete',
    provider_cost numeric(20,8) NOT NULL,
    carrier_cost numeric(20,8) NOT NULL DEFAULT 0,
    allocated_fixed_cost numeric(20,8) NOT NULL DEFAULT 0,
    fx_rate numeric(20,10) NOT NULL DEFAULT 1,
    other_variable_cost numeric(20,8) NOT NULL DEFAULT 0,
    target_gross_margin numeric(8,6) NOT NULL,
    selling_price numeric(20,8),
    tax_code varchar(40),
    tax_behavior varchar(20) NOT NULL DEFAULT 'unspecified',
    pricing_status varchar(20) NOT NULL DEFAULT 'draft',
    source_sync_run_id uuid REFERENCES portal.provider_pricing_sync_runs(id),
    pricing_version varchar(60) NOT NULL,
    effective_from timestamptz NOT NULL,
    effective_to timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    approved_at timestamptz,
    published_at timestamptz,
    CONSTRAINT ck_service_price_country CHECK (country_code = upper(country_code)),
    CONSTRAINT ck_service_price_currency CHECK (
        currency_code = upper(currency_code) AND provider_currency_code = upper(provider_currency_code)
    ),
    CONSTRAINT ck_service_price_costs CHECK (
        provider_cost >= 0 AND carrier_cost >= 0 AND
        allocated_fixed_cost >= 0 AND other_variable_cost >= 0 AND fx_rate > 0
    ),
    CONSTRAINT ck_service_price_margin CHECK (
        target_gross_margin >= 0.50 AND target_gross_margin < 0.95
    ),
    CONSTRAINT ck_service_price_tax_behavior CHECK (
        tax_behavior IN ('inclusive', 'exclusive', 'unspecified')
    ),
    CONSTRAINT ck_service_price_status CHECK (
        pricing_status IN ('draft', 'approved', 'published', 'disabled')
    ),
    CONSTRAINT ck_service_price_cost_completeness CHECK (
        cost_completeness_status IN ('incomplete', 'complete', 'verified')
    ),
    CONSTRAINT ck_service_price_published_guard CHECK (
        pricing_status <> 'published' OR
        (cost_completeness_status = 'verified' AND approved_at IS NOT NULL AND published_at IS NOT NULL AND
         stripe_price_id IS NOT NULL AND selling_price IS NOT NULL AND selling_price > 0 AND
         selling_price >= (provider_cost + carrier_cost + allocated_fixed_cost + other_variable_cost) * fx_rate AND
         ((selling_price - (provider_cost + carrier_cost + allocated_fixed_cost + other_variable_cost) * fx_rate) / selling_price) >= 0.50)
    ),
    CONSTRAINT ck_service_price_dates CHECK (effective_to IS NULL OR effective_to > effective_from),
    CONSTRAINT uq_service_price_version UNIQUE
        (country_code, service_code, rate_category, pricing_version)
);

CREATE INDEX IF NOT EXISTS ix_service_price_active_country
    ON portal.service_price_catalog (country_code, service_code, pricing_status, effective_from DESC);
CREATE UNIQUE INDEX IF NOT EXISTS uq_service_price_stripe_price
    ON portal.service_price_catalog (stripe_price_id)
    WHERE stripe_price_id IS NOT NULL;

COMMENT ON TABLE portal.provider_pricing_sync_runs IS
    'Immutable audit of daily public/provider pricing imports. Failed imports never replace a successful snapshot.';
COMMENT ON TABLE portal.provider_rate_snapshot_items IS
    'Raw provider rate evidence by country, carrier, MCC/MNC and rate type. Snapshot rows are not automatically customer prices.';
COMMENT ON TABLE portal.service_price_catalog IS
    'Country-local customer tariff catalogue. Publication requires complete costs, >=50% gross margin and explicit approval.';

COMMIT;
