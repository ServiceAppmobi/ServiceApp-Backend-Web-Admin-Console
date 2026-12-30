# Portal Basic subscription — implementation status

**Scope:** Website / Property Manager Portal only.  
**Backend:** `.NET 10` in `ServiceApp-Backend-Web-Admin-Console`.  
**Database:** dedicated Portal PostgreSQL only.  
**Commercial owner:** Hexagon Digital Services Delivery Ltd (Hexagon DSD), Stripe account `acct_1Kr8f3FIDTk8pH4C`.

## Implemented in this change

- A deterministic Basic trial policy anchored to the authoritative Dynamics tenant creation timestamp.
- The trial ends exactly 30 days after tenant creation; first login, first property activation, billing-profile creation and checkout cannot restart it.
- A Basic feature allow-list: unlimited residents, 250 MiB archive per billable unit, included email, free system InApp, notices, documents, requests, basic calendars and basic reservations.
- Explicit Basic exclusions: finance, arrears, payment reminders, advanced reservations, fees, suppliers, maintenance, parcels, visitors, QR access, AI allowance, portfolio dashboard, advanced roles, advanced audit, analytics and public API.
- PostgreSQL migration adds the immutable tenant-creation anchor, enforces the 30-day trial timestamps, and creates a tenant-scoped subscription audit table protected by RLS.
- Unit tests cover trial timing, non-renewal on first login, exact expiry, invalid timestamps, Basic inclusions/exclusions and quotas.

## Important: this is not yet a production-activatable subscription flow

The existing API branch currently has only read-only Stripe catalogue retrieval and quote calculation. It does not yet create Stripe Customers or Subscriptions, persist checkout state, process signed Stripe webhooks, or enforce authenticated tenant membership on billing endpoints. The tenant membership resolver is an interface without a production implementation, and the API has no configured authentication or PostgreSQL repository in this branch.

The following dependencies must be completed before enabling paid subscription collection:

1. **Identity and tenant authority:** configure the Portal's real authentication provider and implement membership resolution from Dynamics CRM. A browser-supplied tenant/community ID must never establish access.
2. **Billing profile source:** resolve legal customer name, billing address, country, currency, billable unit count and the immutable CRM tenant creation timestamp server-side.
3. **PostgreSQL runtime:** provision/verify the dedicated Portal PostgreSQL database, least-privilege API and migration roles, apply migrations in order, and test RLS with two tenants. Do not use mobile RDS.
4. **Stripe write flow:** implement idempotent customer/subscription creation in the verified Hexagon DSD account, using existing active country-specific Basic price IDs only. Do not create or alter Stripe products/prices.
5. **Trial-to-paid transition:** set Stripe `trial_end` from the immutable CRM tenant creation timestamp + 30 days; define and test behavior when no payment method is present. Stripe documents the subscription-level `trial_end` field and missing-payment-method behavior; see https://docs.stripe.com/api/subscriptions/create.
6. **Webhook inbox:** verify `Stripe-Signature`, persist event IDs before processing, deduplicate retries, reconcile `customer.subscription.*` and `invoice.*` lifecycle events, and update entitlements only from verified server-side state.
7. **Tax and country readiness:** the current Stripe audit found Portal product tax codes and price tax behavior unset and no Americas tax registrations. Confirm jurisdictional tax treatment and registrations before live checkout. Do not infer tax readiness from Stripe Tax being enabled.
8. **Frontend integration:** replace demo payment controls and the generic unauthenticated `POST /actions` prototype contract with authenticated subscription status, trial countdown, billing details, checkout/portal links and invoice history.
9. **Operational readiness:** add reconciliation, failed-payment grace/suspension rules, audit logging, alerts, backup/restore and an approved cutover/rollback plan.

## Commercial safeguards

- Quantity discounts in the existing code/spec are proposals, not approved sale prices. They must not be applied to a live quote or subscription until approved. This change does not authorize or create discounts.
- Do not use the SERVICEAPP S.L. Stripe account, mobile backend, mobile database or mobile payment flow.
- No production infrastructure, DNS, CloudFront, database or Stripe records are changed by this source-code change.
- Do not claim Basic is live until the dependencies above are implemented, tested and explicitly approved.
