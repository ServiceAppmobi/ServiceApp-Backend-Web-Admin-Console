-- Country-localized provider rate catalog. Dedicated Portal PostgreSQL database only.
-- Do not apply to mobile databases. Apply after the Portal DB and roles are verified.
BEGIN;
CREATE TABLE IF NOT EXISTS portal.provider_rate_snapshots
(
    snapshot_id uuid PRIMARY KEY,
    provider_code varchar(40) NOT NULL,
    country_code char(2) NOT NULL,
    provider_currency char(3) NOT NULL,
    fetched_at timestamptz NOT NULL,
    source_uri text NOT NULL,
    raw_payload jsonb NOT NULL,
    is_complete boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_provider_snapshot_country UNIQUE(snapshot_id, provider_code, country_code),
    CONSTRAINT ck_provider_snapshot_country CHECK (country_code = upper(country_code)),
    CONSTRAINT ck_provider_snapshot_currency CHECK (provider_currency = upper(provider_currency))
);
CREATE INDEX IF NOT EXISTS ix_provider_snapshots_latest
    ON portal.provider_rate_snapshots(provider_code, country_code, fetched_at DESC);

CREATE TABLE IF NOT EXISTS portal.provider_message_rates
(
    id uuid PRIMARY KEY,
    snapshot_id uuid NOT NULL,
    provider_code varchar(40) NOT NULL,
    country_code char(2) NOT NULL,
    carrier_name varchar(160) NOT NULL DEFAULT '',
    mcc varchar(12) NOT NULL DEFAULT '',
    mnc varchar(12) NOT NULL DEFAULT '',
    direction varchar(12) NOT NULL,
    number_type varchar(40) NOT NULL,
    base_price numeric(20,10) NOT NULL,
    current_price numeric(20,10) NOT NULL,
    provider_currency char(3) NOT NULL,
    fetched_at timestamptz NOT NULL,
    CONSTRAINT fk_provider_message_rates_snapshot
        FOREIGN KEY(snapshot_id, provider_code, country_code)
        REFERENCES portal.provider_rate_snapshots(snapshot_id, provider_code, country_code)
        ON DELETE CASCADE,
    CONSTRAINT ck_provider_message_rates_direction CHECK(direction IN ('outbound','inbound')),
    CONSTRAINT ck_provider_message_rates_prices CHECK(base_price >= 0 AND current_price >= 0)
);
CREATE INDEX IF NOT EXISTS ix_provider_message_rates_lookup
    ON portal.provider_message_rates(provider_code, country_code, direction, number_type, fetched_at DESC);

CREATE TABLE IF NOT EXISTS portal.pricing_catalog_versions
(
    catalog_version varchar(64) PRIMARY KEY,
    created_at timestamptz NOT NULL DEFAULT now(),
    effective_at timestamptz NOT NULL,
    source_snapshot_ids uuid[] NOT NULL,
    fx_source varchar(80),
    fx_fetched_at timestamptz,
    margin_floor numeric(6,5) NOT NULL DEFAULT 0.50000,
    publication_status varchar(20) NOT NULL DEFAULT 'draft',
    CONSTRAINT ck_pricing_catalog_margin CHECK(margin_floor >= 0.50 AND margin_floor < 0.95),
    CONSTRAINT ck_pricing_catalog_status CHECK(publication_status IN ('draft','validated','approved','published','rejected'))
);

CREATE TABLE IF NOT EXISTS portal.pricing_catalog_items
(
    id uuid PRIMARY KEY,
    catalog_version varchar(64) NOT NULL REFERENCES portal.pricing_catalog_versions(catalog_version),
    country_code char(2) NOT NULL,
    currency_code char(3) NOT NULL,
    service_code varchar(80) NOT NULL,
    cost_components jsonb NOT NULL,
    total_cost numeric(20,10) NOT NULL,
    target_gross_margin numeric(6,5) NOT NULL,
    net_selling_price numeric(20,10) NOT NULL,
    tax_code varchar(80),
    tax_behavior varchar(20) NOT NULL DEFAULT 'unspecified',
    stripe_product_id varchar(100),
    stripe_price_id varchar(100),
    is_enabled boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT uq_pricing_catalog_item UNIQUE(catalog_version,country_code,service_code),
    CONSTRAINT ck_pricing_catalog_item_cost CHECK(total_cost > 0 AND net_selling_price >= total_cost),
    CONSTRAINT ck_pricing_catalog_item_margin CHECK(target_gross_margin >= 0.50 AND target_gross_margin < 0.95),
    CONSTRAINT ck_pricing_catalog_item_tax CHECK(tax_behavior IN ('inclusive','exclusive','unspecified'))
);
CREATE INDEX IF NOT EXISTS ix_pricing_catalog_items_lookup
    ON portal.pricing_catalog_items(country_code,service_code,catalog_version);
COMMIT;
