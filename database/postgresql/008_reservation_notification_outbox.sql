-- Transactional notification outbox for reservation lifecycle events.
-- This migration is for the dedicated Portal PostgreSQL database only.
CREATE TABLE IF NOT EXISTS portal.reservation_notification_outbox
(
    id uuid PRIMARY KEY,
    tenant_id uuid NOT NULL,
    reservation_id uuid NOT NULL,
    event_type varchar(80) NOT NULL,
    payload jsonb NOT NULL,
    status varchar(20) NOT NULL DEFAULT 'pending',
    attempt_count integer NOT NULL DEFAULT 0,
    available_at timestamptz NOT NULL DEFAULT now(),
    created_at timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz NULL,
    CONSTRAINT ck_reservation_notification_payload_object
        CHECK (jsonb_typeof(payload) = 'object'),
    CONSTRAINT ck_reservation_notification_status
        CHECK (status IN ('pending', 'processing', 'sent', 'failed')),
    CONSTRAINT ck_reservation_notification_attempt_count
        CHECK (attempt_count >= 0),
    CONSTRAINT fk_reservation_notification_reservation
        FOREIGN KEY (tenant_id, reservation_id)
        REFERENCES portal.reservations (tenant_id, id)
);

CREATE INDEX IF NOT EXISTS ix_reservation_notification_pending
    ON portal.reservation_notification_outbox (available_at, created_at)
    WHERE status = 'pending';

CREATE INDEX IF NOT EXISTS ix_reservation_notification_tenant_history
    ON portal.reservation_notification_outbox (tenant_id, reservation_id, created_at DESC);

ALTER TABLE portal.reservation_notification_outbox ENABLE ROW LEVEL SECURITY;
ALTER TABLE portal.reservation_notification_outbox FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS reservation_notification_outbox_tenant_isolation
    ON portal.reservation_notification_outbox;
CREATE POLICY reservation_notification_outbox_tenant_isolation
    ON portal.reservation_notification_outbox
    USING (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = NULLIF(current_setting('portal.tenant_id', true), '')::uuid);

COMMENT ON TABLE portal.reservation_notification_outbox IS
    'Transactional queue of reservation lifecycle events. Delivery workers/providers are separate and must not run before approved configuration.';
