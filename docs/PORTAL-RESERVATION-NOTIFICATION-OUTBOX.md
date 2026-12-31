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

- No scheduler, background worker, email provider, SMS provider, delivery retry policy, recipient resolver or delivery-status UI is included.
- A pending outbox row means only that the event was durably recorded. It does **not** mean an email/SMS was sent.
- Before enabling delivery, implement a worker that claims rows safely (for example with `FOR UPDATE SKIP LOCKED`), applies bounded retries/backoff, records provider outcomes, prevents duplicate delivery, and resolves recipients using verified CRM membership and approved contact preferences.
- Do not configure production delivery or apply this migration until the dedicated Portal PostgreSQL runtime and deployment are separately approved.

All reservation calendars and their operational data remain PostgreSQL-owned. Dynamics CRM is not used as a calendar, availability, reservation or notification-queue store.
