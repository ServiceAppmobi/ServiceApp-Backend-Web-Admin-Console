-- Portal operational data only. Apply only to the dedicated Portal PostgreSQL database after infrastructure approval.
-- Never target the mobile database.
CREATE SCHEMA IF NOT EXISTS portal;

CREATE TABLE IF NOT EXISTS portal.facility_bookings
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    community_crm_id uuid NOT NULL,
    facility_crm_id uuid NOT NULL,
    created_by_subject varchar(200) NOT NULL,
    title varchar(200) NOT NULL,
    starts_at timestamptz NOT NULL,
    ends_at timestamptz NOT NULL,
    status varchar(24) NOT NULL DEFAULT 'requested',
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_facility_bookings_time CHECK (ends_at > starts_at),
    CONSTRAINT ck_facility_bookings_status CHECK (status IN ('requested', 'confirmed', 'cancelled', 'rejected')),
    CONSTRAINT uq_facility_bookings_tenant_id UNIQUE (tenant_id, id)
);

CREATE INDEX IF NOT EXISTS ix_facility_bookings_tenant_calendar
    ON portal.facility_bookings (tenant_id, facility_crm_id, starts_at, ends_at);
CREATE INDEX IF NOT EXISTS ix_facility_bookings_tenant_community
    ON portal.facility_bookings (tenant_id, community_crm_id, created_at DESC);

-- Fail closed when the verified tenant context is absent.
ALTER TABLE portal.facility_bookings ENABLE ROW LEVEL SECURITY;
ALTER TABLE portal.facility_bookings FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS facility_bookings_tenant_isolation ON portal.facility_bookings;
CREATE POLICY facility_bookings_tenant_isolation ON portal.facility_bookings
    USING (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid);

COMMENT ON TABLE portal.facility_bookings IS
    'Portal operational bookings. Dynamics remains authoritative for communities/facilities; SharePoint remains authoritative for files.';
COMMENT ON COLUMN portal.facility_bookings.tenant_id IS
    'Server-resolved tenant scope; never accept as authorization from the browser.';
COMMENT ON COLUMN portal.facility_bookings.community_crm_id IS
    'Reference to existing Dynamics CRM community; not an authorization token.';
COMMENT ON COLUMN portal.facility_bookings.facility_crm_id IS
    'Reference to existing CRM facility; not an authorization token.';

-- Runtime requirements:
-- Provision a dedicated non-owner DB role without BYPASSRLS out-of-band.
-- Grant only required schema/table privileges; keep migration and runtime roles separate.
-- After authenticating the caller and verifying CRM membership, start a transaction
-- and set transaction-local context before tenant queries:
-- SELECT set_config('portal.tenant_id', '<verified-tenant-uuid>', true);
-- Keep context setup and all tenant queries in that same transaction.
-- Never run application queries as the schema/table owner or migration role.