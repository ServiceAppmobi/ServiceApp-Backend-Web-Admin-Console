-- Reservation domain foundation for Pool, Gym and the eight additional modules.
-- Apply only to the dedicated Portal PostgreSQL database after infrastructure approval.
-- This migration is NOT applied to production by committing this file.
CREATE SCHEMA IF NOT EXISTS portal;

CREATE TABLE IF NOT EXISTS portal.reservation_module_settings
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    community_crm_id uuid NOT NULL,
    module_key varchar(40) NOT NULL,
    is_enabled boolean NOT NULL DEFAULT false,
    time_zone_id varchar(100) NOT NULL,
    operating_hours jsonb NOT NULL DEFAULT '{}'::jsonb,
    booking_horizon_days integer NOT NULL,
    minimum_lead_time_minutes integer NOT NULL DEFAULT 0,
    cancellation_deadline_minutes integer NOT NULL DEFAULT 0,
    requires_approval boolean NOT NULL DEFAULT true,
    policy_version integer NOT NULL DEFAULT 1,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_reservation_module_key CHECK (module_key IN
        ('pool', 'gym', 'ev_charger', 'guest_parking', 'spa_sauna',
         'courts_fields', 'community_hall', 'grill_garden', 'coworking', 'work_room')),
    CONSTRAINT ck_reservation_module_horizon CHECK (booking_horizon_days > 0),
    CONSTRAINT ck_reservation_module_lead CHECK (minimum_lead_time_minutes >= 0),
    CONSTRAINT ck_reservation_module_cancel CHECK (cancellation_deadline_minutes >= 0),
    CONSTRAINT ck_reservation_module_policy_version CHECK (policy_version > 0),
    CONSTRAINT ck_reservation_module_hours_object CHECK (jsonb_typeof(operating_hours) = 'object'),
    CONSTRAINT uq_reservation_module_community UNIQUE (tenant_id, community_crm_id, module_key),
    CONSTRAINT uq_reservation_module_tenant_id UNIQUE (tenant_id, id),
    CONSTRAINT uq_reservation_module_tenant_id_key UNIQUE (tenant_id, id, module_key)
);

CREATE TABLE IF NOT EXISTS portal.reservation_resources
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    community_crm_id uuid NOT NULL,
    module_settings_id uuid NOT NULL,
    module_key varchar(40) NOT NULL,
    name varchar(200) NOT NULL,
    description text NULL,
    capacity integer NOT NULL DEFAULT 1,
    is_exclusive boolean NOT NULL DEFAULT true,
    is_active boolean NOT NULL DEFAULT true,
    attributes jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_reservation_resource_capacity CHECK (capacity > 0),
    CONSTRAINT ck_reservation_resource_exclusive_capacity CHECK (NOT is_exclusive OR capacity = 1),
    CONSTRAINT ck_reservation_resource_attributes_object CHECK (jsonb_typeof(attributes) = 'object'),
    CONSTRAINT uq_reservation_resource_tenant_id UNIQUE (tenant_id, id),
    CONSTRAINT uq_reservation_resource_module_scope UNIQUE (tenant_id, id, module_key, community_crm_id),
    CONSTRAINT fk_reservation_resource_module FOREIGN KEY (tenant_id, module_settings_id, module_key)
        REFERENCES portal.reservation_module_settings (tenant_id, id, module_key)
);

CREATE INDEX IF NOT EXISTS ix_reservation_resources_tenant_module
    ON portal.reservation_resources (tenant_id, community_crm_id, module_key, is_active);

CREATE TABLE IF NOT EXISTS portal.reservation_resource_policies
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    resource_id uuid NOT NULL,
    slot_duration_minutes integer NOT NULL,
    maximum_reservation_minutes integer NOT NULL,
    turnover_buffer_minutes integer NOT NULL DEFAULT 0,
    maximum_party_size integer NOT NULL DEFAULT 1,
    module_options jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_resource_policy_slot CHECK (slot_duration_minutes > 0),
    CONSTRAINT ck_resource_policy_max_duration CHECK (maximum_reservation_minutes >= slot_duration_minutes),
    CONSTRAINT ck_resource_policy_buffer CHECK (turnover_buffer_minutes >= 0),
    CONSTRAINT ck_resource_policy_party CHECK (maximum_party_size > 0),
    CONSTRAINT ck_resource_policy_options_object CHECK (jsonb_typeof(module_options) = 'object'),
    CONSTRAINT uq_resource_policy_tenant_resource UNIQUE (tenant_id, resource_id),
    CONSTRAINT fk_resource_policy_resource FOREIGN KEY (tenant_id, resource_id)
        REFERENCES portal.reservation_resources (tenant_id, id)
);

CREATE TABLE IF NOT EXISTS portal.reservation_availability_blocks
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    community_crm_id uuid NOT NULL,
    resource_id uuid NOT NULL,
    starts_at timestamptz NOT NULL,
    ends_at timestamptz NOT NULL,
    reason varchar(500) NOT NULL,
    created_by_subject varchar(200) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_reservation_block_time CHECK (ends_at > starts_at),
    CONSTRAINT fk_reservation_block_resource FOREIGN KEY (tenant_id, resource_id)
        REFERENCES portal.reservation_resources (tenant_id, id)
);

CREATE INDEX IF NOT EXISTS ix_reservation_blocks_calendar
    ON portal.reservation_availability_blocks (tenant_id, resource_id, starts_at, ends_at);

CREATE TABLE IF NOT EXISTS portal.reservations
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    community_crm_id uuid NOT NULL,
    resource_id uuid NOT NULL,
    module_key varchar(40) NOT NULL,
    requested_by_crm_contact_id uuid NOT NULL,
    created_by_subject varchar(200) NOT NULL,
    starts_at timestamptz NOT NULL,
    ends_at timestamptz NOT NULL,
    status varchar(24) NOT NULL DEFAULT 'requested',
    party_size integer NOT NULL DEFAULT 1,
    details jsonb NOT NULL DEFAULT '{}'::jsonb,
    idempotency_key varchar(200) NOT NULL,
    decided_by_subject varchar(200) NULL,
    decided_at timestamptz NULL,
    decision_reason varchar(1000) NULL,
    cancelled_by_subject varchar(200) NULL,
    cancelled_at timestamptz NULL,
    completed_at timestamptz NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_reservation_time CHECK (ends_at > starts_at),
    CONSTRAINT ck_reservation_status CHECK (status IN
        ('requested', 'confirmed', 'rejected', 'cancelled', 'completed')),
    CONSTRAINT ck_reservation_party_size CHECK (party_size > 0),
    CONSTRAINT ck_reservation_details_object CHECK (jsonb_typeof(details) = 'object'),
    CONSTRAINT ck_reservation_idempotency_nonblank CHECK (length(btrim(idempotency_key)) > 0),
    CONSTRAINT ck_reservation_module_key CHECK (module_key IN
        ('pool', 'gym', 'ev_charger', 'guest_parking', 'spa_sauna',
         'courts_fields', 'community_hall', 'grill_garden', 'coworking', 'work_room')),
    CONSTRAINT uq_reservation_idempotency UNIQUE (tenant_id, idempotency_key),
    CONSTRAINT uq_reservation_tenant_id UNIQUE (tenant_id, id),
    CONSTRAINT fk_reservation_resource FOREIGN KEY
        (tenant_id, resource_id, module_key, community_crm_id)
        REFERENCES portal.reservation_resources (tenant_id, id, module_key, community_crm_id)
);

CREATE INDEX IF NOT EXISTS ix_reservations_calendar
    ON portal.reservations (tenant_id, resource_id, starts_at, ends_at)
    WHERE status IN ('requested', 'confirmed');
CREATE INDEX IF NOT EXISTS ix_reservations_community_history
    ON portal.reservations (tenant_id, community_crm_id, created_at DESC);

CREATE TABLE IF NOT EXISTS portal.reservation_audit_events
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    reservation_id uuid NOT NULL,
    actor_subject varchar(200) NOT NULL,
    actor_crm_contact_id uuid NULL,
    action varchar(40) NOT NULL,
    previous_status varchar(24) NULL,
    new_status varchar(24) NULL,
    reason varchar(1000) NULL,
    correlation_id varchar(200) NULL,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT fk_reservation_audit_reservation FOREIGN KEY (tenant_id, reservation_id)
        REFERENCES portal.reservations (tenant_id, id)
);

CREATE TABLE IF NOT EXISTS portal.reservation_configuration_audit_events
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    community_crm_id uuid NOT NULL,
    module_key varchar(40) NOT NULL,
    resource_id uuid NULL,
    actor_subject varchar(200) NOT NULL,
    action varchar(50) NOT NULL,
    details jsonb NOT NULL DEFAULT '{}'::jsonb,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_reservation_config_audit_details_object CHECK (jsonb_typeof(details) = 'object'),
    CONSTRAINT fk_reservation_config_audit_resource FOREIGN KEY (tenant_id, resource_id)
        REFERENCES portal.reservation_resources (tenant_id, id)
);

CREATE INDEX IF NOT EXISTS ix_reservation_configuration_audit_history
    ON portal.reservation_configuration_audit_events
       (tenant_id, community_crm_id, module_key, occurred_at DESC);

CREATE INDEX IF NOT EXISTS ix_reservation_audit_history
    ON portal.reservation_audit_events (tenant_id, reservation_id, occurred_at);

-- Tenant isolation is fail-closed when the transaction-local verified context is absent.
DO $$
DECLARE
    table_name text;
BEGIN
    FOREACH table_name IN ARRAY ARRAY[
        'reservation_module_settings',
        'reservation_resources',
        'reservation_resource_policies',
        'reservation_availability_blocks',
        'reservations',
        'reservation_audit_events',
        'reservation_configuration_audit_events'
    ]
    LOOP
        EXECUTE format('ALTER TABLE portal.%I ENABLE ROW LEVEL SECURITY', table_name);
        EXECUTE format('ALTER TABLE portal.%I FORCE ROW LEVEL SECURITY', table_name);
        EXECUTE format('DROP POLICY IF EXISTS %I ON portal.%I',
            table_name || '_tenant_isolation', table_name);
        EXECUTE format(
            'CREATE POLICY %I ON portal.%I USING (tenant_id = NULLIF(current_setting(''portal.tenant_id'', true), '''')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting(''portal.tenant_id'', true), '''')::uuid)',
            table_name || '_tenant_isolation', table_name);
    END LOOP;
END $$;

COMMENT ON SCHEMA portal IS
    'Dedicated Portal operational data. CRM-owned communities and membership remain authoritative in Dynamics CRM.';
COMMENT ON TABLE portal.reservation_module_settings IS
    'Independent module enablement and community policy for Pool, Gym and eight additional reservation modules.';
COMMENT ON TABLE portal.reservation_resources IS
    'Portal operational resources; community_crm_id is a reference, never an authorization token.';
COMMENT ON TABLE portal.reservations IS
    'Tenant-scoped reservation lifecycle. Backend must enforce capacity and overlap transactionally.';
COMMENT ON TABLE portal.reservation_audit_events IS
    'Append-only audit history for reservation lifecycle and manager decisions.';
COMMENT ON TABLE portal.reservation_configuration_audit_events IS
    'Append-only audit history for module policy, resource and availability-block configuration changes.';

-- Runtime implementation requirements (not granted by this migration):
-- * Use a dedicated non-owner role without BYPASSRLS.
-- * Runtime role must not own these tables and must not be a migration role.
-- * Start a transaction, verify Cognito -> CRM Contact identity and current CRM membership,
--   then set transaction-local context: SELECT set_config('portal.tenant_id', '<verified-id>', true).
-- * For capacity > 1, lock the resource row (SELECT ... FOR UPDATE) before counting concurrent
--   requested/confirmed reservations and inserting/approving a reservation.
-- * Enforce turnover buffers and availability blocks in that same transaction.
-- * Exclusive resources also require a database-level overlap constraint or equivalent
--   transaction-safe locking. Do not rely on a UI availability pre-check.
-- * Keep all seven tables tenant-scoped; no query may run outside verified tenant context.
-- * This migration does not migrate or replace existing Pool/Gym CRM bookings.
