# Expiring documents and legal-deadline reminders

## Scope
This increment defines the backend data and policy foundation for the Portal module:
- contracts;
- AVCB and CLCB certificates;
- LGPD / RODO compliance records;
- licenses;
- configurable additional document types.

SharePoint remains the document binary store. The Portal database stores tenant-scoped metadata, dates, SharePoint references, reminder outbox rows and audit events. Dynamics CRM remains authoritative for communities and CRM identity/membership.

## Reminder policy
Default reminder offsets are 90, 60, 30, 7 and 1 day before expiry, plus the expiry date. The schedule is configurable per document. The processing policy is date-based; a production worker must use the tenant's verified IANA time zone when selecting the processing date.

- Basic: email only.
- Pro and Enterprise: email and SMS; bulk reminders/digests are permitted.
- Bulk means a server-generated summary grouped by tenant/community and must not expose another tenant's documents.
- Plan/entitlement must be resolved server-side from verified subscription state. The browser cannot select its own plan or channels.

## Reliability and security
- Unique database constraints make each document/offset/channel occurrence idempotent.
- Provider dispatch must use the shared notification outbox contract, retries and provider callbacks. A provider timeout must be reconciled before retry.
- RLS is enabled and forced on all three tables. Runtime uses a non-owner role without BYPASSRLS and sets transaction-local tenant context only after identity/membership verification.
- Audit rows record changes and dispatch lifecycle.
- Never put document contents, access tokens or sensitive personal data in logs.

## Current implementation boundary
This increment adds the policy and schema only. It does not claim that reminders are being sent in production. The current API shell has no production Portal authentication/membership resolver, PostgreSQL runtime repository, scheduler/worker or configured email/SMS provider adapters. Those integrations must be completed and tested before enabling UI controls or claiming automated delivery.

## Acceptance checks still required
1. Confirm real Portal identity and Dynamics membership mapping.
2. Provision and verify the dedicated Portal PostgreSQL database and runtime role.
3. Implement authenticated document CRUD/list APIs and SharePoint reference validation.
4. Implement a daily scheduler using tenant time zones and transactional outbox enqueue.
5. Connect Basic email and Pro/Enterprise email+SMS to approved provider adapters, with delivery callbacks and retries.
6. Implement tenant-scoped bulk digest generation for Pro/Enterprise.
7. Wire the Portal UI and verify feature gating from server-side entitlements.
8. Test RLS, idempotency, retries, audit, backup/restore and operational alerts.
9. Complete integration/UAT before any production deployment.
