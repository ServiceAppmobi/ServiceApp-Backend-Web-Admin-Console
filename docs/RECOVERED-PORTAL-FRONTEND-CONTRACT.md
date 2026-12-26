# Recovered Portal frontend contract — source audit

Source archive: `Property-Manager/Portal+Zarzadcy+Nieruchomosci+Konsola.tar.gz`
Recovered in-memory and inspected: `App.tsx` (271,620 bytes) and `index.css` (2,752 bytes). No production files were changed by this inspection.

## Existing API contract in App.tsx
The React app sends POST requests to the relative URL `actions` with JSON:
```json
{ "action": "records.list | records.create | records.replace | records.delete", "args": { "...": "..." } }
```
It expects JSON response with `data`, and treats HTTP errors or a top-level `error` as failure.

Collections currently referenced by the UI:
- portal_cases
- portal_announcements
- portal_proposals
- portal_votes
- portal_bookings
- portal_account_settings
- portal_facility_blocks
- portal_messages
- portal_videoconferences

Create currently passes an `idempotency_key`; replace and delete identify records by collection and record ID. The frontend currently has no visible localStorage usage in the inspected App.tsx. Account settings are keyed by a community name in the record value; this is not a secure tenant identity and must be replaced with server-derived tenant membership before production use.

## Confirmed prototype behavior / blockers
- Message compose currently calls `saveMessageRecord` and then displays “sent”; it does not call an SMS, email, or InApp provider in the inspected source.
- Bulk messaging simulates progress with a browser timeout loop and saves one history record; it does not send to each recipient.
- Email is not confirmed as server-sent by this source.
- Manual InApp is not confirmed as delivered by a push/inbox provider.
- The prototype has seed/demo records and sample personal/contact data embedded in the UI. These must not be migrated as real customer data.
- Settings include demo payment fields and PIX toggles. Portal payments must instead be Hexagon DSD Stripe only; remove PIX/Boleto from the Portal payment contract, without changing mobile ServiceApp payment flows.
- The prototype's `createdOn` values are hard-coded examples and cannot be used as account creation timestamps for the 30-day trial.

## Backend compatibility plan
Implement a versioned API while retaining a temporary adapter for the existing `POST /actions` request envelope. All collection access must be tenant-scoped from authenticated server identity; never trust a community name or tenant ID supplied by the browser. Restrict collections and fields using allowlists. Add row version/concurrency controls and unique idempotency constraints. Deletions require authorization and audit records.

Before connecting the Portal UI:
1. Establish real authentication, tenant, property, unit and role models.
2. Select an isolated persistent database; do not use the mobile database `izarzadcaprod2`.
3. Define schema/migrations and backup/restore.
4. Implement record APIs with tenant authorization and integration tests.
5. Replace simulated notification sends with provider-backed dispatch and transactional outbox.
6. Replace demo payment controls with Hexagon DSD Stripe integration after its account is connected and verified.

## Safety
This source audit does not prove that the current production Portal is connected to any functioning backend. The observed frontend contract is not permission to expose a public, unauthenticated generic CRUD endpoint.
