# Notification and usage billing contract (design baseline)

This document is a contract for implementation; it does not claim that provider integrations or billing are live.

## Send command
`POST /api/v1/notifications`

Required fields:
- `channel`: `inapp`, `email`, `sms`, `whatsapp`
- `sourceType`: `manual` or `system`
- `recipientId`
- `templateId` or validated content payload
- `idempotencyKey`

Server-derived fields:
- authenticated tenant and actor
- channel/source billability policy
- currency, pricing version, subscription entitlement
- usage unit count and provider route

## Usage policy
| Channel/source | Customer charge | Cost tracking |
|---|---:|---|
| InApp manual | Billable according to approved local tariff | Yes |
| InApp system | Free | Yes where applicable |
| Email | Included in subscription; no per-message charge | Yes |
| SMS | Usage-based, per segment | Yes |
| WhatsApp | Usage-based by applicable category | Yes |

## Expiring-document reminder policy
- Automatic expiry reminders are system notifications, never manual InApp billable sends.
- Basic receives email reminders only; email is included in the subscription.
- Pro and Enterprise may receive email and SMS reminders, subject to country-specific SMS usage billing.
- Bulk reminder summaries are available to Pro and Enterprise only.
- A reminder is not considered delivered until the provider callback or equivalent delivery evidence is recorded.

## State model
`Pending -> Accepted -> Delivered` with terminal `Failed` or `Undelivered` states where provider callbacks support them. Provider acceptance and final delivery are distinct facts.

A unique constraint on (tenant_id, idempotency_key) prevents duplicate logical sends. Provider callback events have their own unique provider event ID. Usage ledger entries reference the logical send ID and are unique per send and charge component.

## Usage ledger minimum fields
tenant_id, send_id, channel, source_type, status, provider, provider_message_id, provider_status, units, actual_cost, cost_currency, billable_amount, billable_currency, subscription_included, pricing_version, created_at, accepted_at, delivered_at, failed_at.

## Failure and retry rules
- A timeout after provider acceptance is reconciled by idempotency key/provider reference before any retry.
- A failed send is not billable unless the provider's contract charges for it; record actual provider cost separately.
- A retried request returns the existing operation.
- Billing rows are written once; no client-side second request to record usage.
- Never mark email as sent merely because the browser opened `mailto:`.

## Open dependencies before implementation
- Confirm Portal identity/tenant model and persistent database.
- Select actual email provider and credentials.
- Confirm InApp delivery mechanism (web push, service worker, or in-portal inbox).
- Verify Twilio and Meta commercial rates per target country.
- Verify Hexagon DSD Stripe access before subscription/payment integration.
