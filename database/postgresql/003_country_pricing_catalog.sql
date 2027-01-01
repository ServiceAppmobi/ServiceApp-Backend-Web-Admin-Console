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

COMMIT;
