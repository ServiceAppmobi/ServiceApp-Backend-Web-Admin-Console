# Portal notification delivery provider configuration

**Required provider routing**

- Email notifications must be delivered through the organisation's Microsoft Exchange service.
- SMS notifications must be delivered through Twilio.
- These are separate channels. Do not send email through Twilio, SMS through Exchange, or silently fall back to Resend, a generic SMTP relay, another provider, or the mobile application's notification backend.
- WhatsApp and voice are not enabled by this notification configuration; they remain separate Twilio capabilities and require their own approved workflows.

## Non-secret application configuration

The committed `appsettings.json` declares only the provider selection:

```json
{
  "Notifications": {
    "Email": { "Provider": "Exchange" },
    "Sms": { "Provider": "Twilio" }
  }
}
```

Provider selection is not evidence that delivery is active. The current Portal notification outbox is a durable PostgreSQL queue. A Twilio SMS REST sender is implemented and registered in the API dependency container, but it is not called by a worker and delivery remains disabled.

## Runtime secrets and connection settings

Supply credentials only through the approved runtime secret store / environment injection. Never commit credentials, place them in frontend code, or return them from readiness/diagnostic endpoints.

Twilio settings required by the SMS sender:
- `TWILIO_ACCOUNT_SID`
- `TWILIO_AUTH_TOKEN`
- Exactly one approved sender configuration: `TWILIO_FROM_NUMBER` or `TWILIO_MESSAGING_SERVICE_SID`

Exchange settings reserved for the future email adapter:
- `EXCHANGE_ENDPOINT` (the approved Exchange service endpoint)
- `EXCHANGE_SENDER_ADDRESS` (the approved sender mailbox)
- `EXCHANGE_AUTH_SECRET` (secret material for the Exchange authentication method selected by the organisation)

The exact Exchange authentication/transport mode (for example, the organisation's supported Exchange API or SMTP/OAuth arrangement) must be confirmed against the actual Exchange deployment before implementing the adapter. Do not assume Exchange Online, on-premises Exchange, Graph, basic SMTP authentication, or invent an endpoint.

## Delivery rules

1. The worker must read only tenant-scoped outbox events and resolve recipients through verified CRM contact/membership data and approved communication preferences.
2. Email event → Exchange adapter only. SMS event → Twilio adapter only.
3. Missing provider configuration, authentication failure, or rejected delivery must be recorded as a safe error code and retried using the existing bounded lease/retry mechanism. Do not mark an event sent before the provider confirms acceptance.
4. Use a stable idempotency/deduplication key per outbox event and channel. Do not log message bodies, access tokens, phone numbers, email addresses, or provider secrets.
5. Provider credentials and sender identities must be validated in the dedicated Portal runtime, separately from mobile ServiceApp configuration.
6. Do not activate a worker, apply production migrations, or send live messages until provider connection details, sender identities, recipient rules, and production deployment are explicitly approved and tested.

## Current implementation boundary

The PostgreSQL outbox, lease fencing and retry storage are implemented. The Exchange/Twilio provider selection is explicit in non-secret application configuration. The Twilio SMS REST sender is implemented with E.164 validation, Basic authentication, sender-number/Messaging-Service selection, bounded HTTP timeout and sanitized provider errors; it is registered but not invoked. Twilio request tests cover sender selection, missing credentials, invalid destination and provider rejection. The Exchange adapter, worker scheduling, credential injection, recipient resolution, delivery history UI, and live connectivity tests remain unimplemented. A pending outbox row still means queued, not sent.

All Portal calendars, reservations, audit events and notification queue records remain in the dedicated Portal PostgreSQL database. Dynamics CRM remains the source of truth for CRM-owned contacts, communities, memberships and permissions.

---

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

- No scheduler, hosted background worker, Exchange email provider, recipient resolver or delivery-status UI is included. The Twilio sender is present but is not connected to the outbox.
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

GitHub Actions run **52935939464** on commit `681b0342e2e4c6ba024e1d0423ddc2c08340a97c` completed successfully: container initialization, checkout, .NET setup, Restore, Build and Test all passed. This run includes the Twilio sender configuration and provider-error unit tests. Earlier PostgreSQL integration run **52928738930** on commit `b8bd203f4d3adae19b24ce059ac7d4b16f41aa6d` also passed, covering tenant isolation, concurrent exclusive-resource booking, event/audit creation, lease fencing, expired-lease reclamation and terminal failure at the configured attempt limit. CI verifies the test environment only; it is not a production connectivity or delivery test.


## Twilio sender implementation status (31 December 2026)

`src/ServiceApp.WebPortal.Api/Notifications/TwilioSmsSender.cs` submits form-encoded messages to the Twilio Messages REST endpoint using runtime-only account credentials. It validates E.164 destinations and requires exactly one of `TWILIO_FROM_NUMBER` or `TWILIO_MESSAGING_SERVICE_SID`. Provider response bodies are not included in thrown errors. The sender is registered through `IHttpClientFactory` with a 20-second client timeout. Unit tests are in `tests/ServiceApp.WebPortal.Api.Tests/TwilioSmsSenderTests.cs`. This component is not yet called by a worker, and `Notifications:DeliveryEnabled` remains false.


## Outbox input validation tests (31 December 2026)

`tests/ServiceApp.WebPortal.Api.Tests/PortalReservationOutboxStoreValidationTests.cs` adds pre-database validation coverage for empty tenant/event/lease identifiers, batch sizes outside 1–100, and unsafe or oversized retry error codes. GitHub Actions run **52939197294** on commit `c4d62a2515901b26f260060f00ff7cf8369cf27b` completed successfully: container initialization, checkout, .NET setup, Restore, Build and Test all passed. These tests verify rejection before a database connection is opened; they do not replace PostgreSQL integration tests or provider delivery tests.


The documentation update itself was verified by GitHub Actions run **52942674481** on commit `38e1db082aed2b632ec46e2f64e7be2a3f077f59`: Restore, Build and Test all completed successfully. The run verifies the repository build and automated tests only; it does not establish Exchange connectivity, Twilio account validity, CRM recipient resolution or live delivery.


## CI test-count detail

The full GitHub Actions run **52942674481** completed with **185 passed, 0 failed, 0 skipped** tests. Restore and Build also succeeded. The log contains NuGet compatibility warning **NU1701** for the legacy Microsoft.CrmSdk.CoreAssemblies and Microsoft.CrmSdk.Deployment packages restored against net10.0; this is a compatibility warning, not a test failure, and should be assessed separately before changing CRM SDK dependencies. The PostgreSQL test log also records a serialization conflict during concurrent reservation creation; the concurrency test suite passed, so this is an expected contention outcome in the tested scenario, not an unhandled CI failure.
