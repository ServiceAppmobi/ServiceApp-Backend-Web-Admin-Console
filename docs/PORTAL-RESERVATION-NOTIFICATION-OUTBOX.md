# Reservation notification outbox

**Status:** PostgreSQL outbox foundation implemented on the Portal backend branch. This is not a notification delivery service and is not production activated.

## Data flow

Every reservation lifecycle audit event is written in the same PostgreSQL transaction as a matching row in `portal.reservation_notification_outbox`. Supported event names include:

- `reservation.created`
- `reservation.rescheduled`
- `reservation.approved`
- `reservation.rejected`
- `reservation.cancelled`
- `reservation.completed`

The payload is a JSON object containing the reservation ID, event type, previous/new status and optional decision reason. It intentionally excludes resident contact details and credentials; a future delivery worker must resolve recipients through approved server-side identity and membership services.

## Isolation and reliability

- Migration: `database/postgresql/008_reservation_notification_outbox.sql`.
- Forced PostgreSQL row-level security uses the same transaction-local verified `portal.tenant_id` context as reservation data.
- The outbox row and lifecycle audit commit or roll back together; no event is queued for a rolled-back reservation operation.
- A pending-event index supports future worker polling.
- PostgreSQL integration tests verify the outbox table has forced RLS and that a successful reservation produces exactly one `reservation.created` JSON event.

## Not implemented yet

- No scheduler, hosted background worker, email provider, SMS provider, recipient resolver or delivery-status UI is included.
- A pending outbox row means only that the event was durably recorded. It does **not** mean an email/SMS was sent.
- The storage retry policy is implemented below, but provider outcome handling, end-to-end idempotent delivery and contact-preference resolution still require a real delivery worker and approved provider integrations.
- Do not configure production delivery or apply this migration until the dedicated Portal PostgreSQL runtime and deployment are separately approved.

All reservation calendars and their operational data remain PostgreSQL-owned. Dynamics CRM is not used as a calendar, availability, reservation or notification-queue store.

## Lease and retry foundation

Migration `009_reservation_notification_leases.sql` adds a two-minute lease token, bounded attempt count (default eight), and a safe error-code field. Migration `010_reservation_notification_expired_lease_index.sql` adds a partial index for efficiently finding expired `processing` leases without scanning the pending-event queue. `PortalReservationOutboxStore` provides tenant-scoped batch claiming with PostgreSQL `FOR UPDATE SKIP LOCKED`, lease fencing for completion/retry, and capped exponential retry delay (30 seconds up to one hour). Expired leases can be reclaimed; a worker holding an expired or superseded token cannot mark an event sent or reschedule it.

This is still a storage primitive, not a running worker. The API registers the store for a future approved worker, but no hosted service, timer, provider credentials, recipient resolution, or actual email/SMS delivery has been enabled. A delivery worker must only call these methods after it has independently established the tenant scope and approved provider configuration.

## Calendar snapshot consistency

The module availability endpoint now reads resources, reservations and availability blocks in one PostgreSQL `REPEATABLE READ` transaction after setting the verified tenant RLS context. This prevents a calendar response from combining three different database snapshots when a reservation or block changes while the endpoint is reading. The HTTP response keeps the established top-level `resources`, `reservations` and `blocks` fields expected by the Portal client.


## Latest automated verification

GitHub Actions run **52928738930** on commit `b8bd203f4d3adae19b24ce059ac7d4b16f41aa6d` completed successfully: Restore, Build and Test all passed. The PostgreSQL integration test suite includes checks for tenant isolation, concurrent exclusive-resource booking, event/audit creation, lease fencing, expired-lease reclamation and terminal failure at the configured attempt limit. This CI result verifies the test environment only; it is not a production connectivity or delivery test.
