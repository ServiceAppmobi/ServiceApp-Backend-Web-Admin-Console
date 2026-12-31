-- Durable lease and retry metadata for the dedicated Portal notification outbox.
-- No provider is invoked by this migration or by the reservation API.
ALTER TABLE portal.reservation_notification_outbox
    ADD COLUMN IF NOT EXISTS lease_token uuid NULL,
    ADD COLUMN IF NOT EXISTS lease_until timestamptz NULL,
    ADD COLUMN IF NOT EXISTS last_error_code varchar(120) NULL,
    ADD COLUMN IF NOT EXISTS max_attempts integer NOT NULL DEFAULT 8;

ALTER TABLE portal.reservation_notification_outbox
    DROP CONSTRAINT IF EXISTS ck_reservation_notification_max_attempts;
ALTER TABLE portal.reservation_notification_outbox
    ADD CONSTRAINT ck_reservation_notification_max_attempts
    CHECK (max_attempts BETWEEN 1 AND 20);

ALTER TABLE portal.reservation_notification_outbox
    DROP CONSTRAINT IF EXISTS ck_reservation_notification_lease;
ALTER TABLE portal.reservation_notification_outbox
    ADD CONSTRAINT ck_reservation_notification_lease
    CHECK (
        (status = 'processing' AND lease_token IS NOT NULL AND lease_until IS NOT NULL)
        OR
        (status <> 'processing' AND lease_token IS NULL AND lease_until IS NULL)
    );

CREATE INDEX IF NOT EXISTS ix_reservation_notification_claim
    ON portal.reservation_notification_outbox (tenant_id, available_at, created_at)
    WHERE status = 'pending';

COMMENT ON COLUMN portal.reservation_notification_outbox.lease_token IS
    'Fencing token: only the worker holding the current token may complete or retry this event.';
COMMENT ON COLUMN portal.reservation_notification_outbox.max_attempts IS
    'Bounded delivery attempts before the event is marked failed; default 8.';
