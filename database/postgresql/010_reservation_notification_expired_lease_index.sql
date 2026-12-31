-- Speed up reclaiming notification events whose worker lease expired.
-- Keep this separate from the pending-event index: processing rows are queried by lease_until.
CREATE INDEX IF NOT EXISTS ix_reservation_notification_expired_lease
    ON portal.reservation_notification_outbox (tenant_id, lease_until, created_at)
    WHERE status = 'processing';

COMMENT ON INDEX portal.ix_reservation_notification_expired_lease IS
    'Supports tenant-scoped reclamation of expired notification worker leases.';
