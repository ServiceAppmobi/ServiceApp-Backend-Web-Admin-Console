# Portal Basic trial API contract

Status: implementation contract; endpoints are not yet exposed by the API.

## Business rule

- Basic trial starts at the trusted Dynamics CRM community creation timestamp and lasts 30 days.
- No payment method is collected or required at trial activation.
- Show a persistent popup at 7 days remaining and again at 1 day remaining. Include the exact expiry timestamp and a card-payment action.
- When the trial expires without a Stripe-confirmed active paid subscription, restrict the tenant to billing-only access. All community operations, modules, write endpoints, file uploads, messaging and reservation operations are blocked.
- Keep sign-in, billing status, invoices/payment history, Checkout and support available. Preserve stored customer data; do not delete it or prevent lawful export/retention.
- Restore full access only after a verified Stripe webhook/reconciliation confirms an active paid subscription. Never trust a browser return URL as proof of payment.

## Required API contract

The existing legacy Portal frontend sends a CRM account selector. It is not proof of authorization. The current same-origin CRM session must be authenticated server-side and the server must resolve the account to a tenant and verify membership before returning any billing state or creating Checkout.

### Read status

`GET /api/billing/status?accountId={crmAccountGuid}`

Response:
```json
{
  "billingStatus": "trialing",
  "accessMode": "full",
  "trialStartedAt": "2026-12-01T10:00:00Z",
  "trialEndsAt": "2026-12-31T10:00:00Z",
  "remainingDays": 7,
  "reminder": "seven_days",
  "canStartTrialWithoutPaymentMethod": true,
  "mustOfferCardPayment": true
}
```

Allowed `accessMode`: `full` or `billing_only`. Allowed `reminder`: `none`, `seven_days`, `one_day`, `expired`. Values are calculated on the server from immutable timestamps and the reconciled billing state. Never use client time or local storage.

### Start card payment

`POST /api/billing/checkout`

Request:
```json
{ "accountId": "CRM account GUID" }
```

The server resolves tenant, country, currency, package, billable unit count and active Stripe Price IDs. It creates a Stripe Checkout Session for a paid recurring subscription without a trial. It must not accept amount, price ID, currency, customer ID, or tenant ID from the browser. The Checkout Session URL must use HTTPS and a short expiry. Use an idempotency key scoped to tenant + intended checkout attempt.

Response:
```json
{ "checkoutUrl": "https://checkout.stripe.com/..." }
```

### Entitlement enforcement

Every Portal API operation must check server-side access mode inside the authenticated tenant context. UI hiding is supplementary only. When `billing_only`, deny all business routes with HTTP 402 (or the established API billing-restriction response) while allowing only billing, Checkout, invoice/payment history, authentication/session recovery and support routes.

### Stripe webhook and reconciliation

- Verify Stripe signature using the raw request body and configured endpoint secret.
- Persist the Stripe event ID to `portal.stripe_webhook_inbox` before processing; duplicate event IDs must be idempotent.
- Process subscription and invoice lifecycle events; reconcile the current subscription directly with Stripe when events arrive out of order.
- Only a reconciled active subscription restores full access.
- If Checkout completes but the invoice/payment has not succeeded, do not restore access.
- Keep event processing separate from the tenant-facing runtime role and do not expose webhook inbox data to Portal users.

## Current implementation boundary

`PortalTrialPolicy` implements and tests the pure date/status decision only. The API currently has no authenticated tenant resolver, no CRM session bridge, no database connection/transaction layer, no Stripe Checkout writer, and no webhook endpoint. Do not expose the above routes until those dependencies are implemented and security-tested. The existing read-only Stripe catalogue endpoint remains read-only.
