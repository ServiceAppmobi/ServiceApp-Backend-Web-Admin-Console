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
| InApp manual and system | Same prepaid monthly bundle; overage per delivered notification after quota | Yes |
| InApp system | Same prepaid monthly bundle as manual InApp | Yes where applicable |
| Email | Included in subscription; no per-message charge | Yes |
| SMS | Prepaid monthly bundle charged upfront; overage per actual segment after quota | Yes |
| WhatsApp | Prepaid monthly bundle charged upfront; overage per billable message/category after quota | Yes |

## Bundle and storage billing
- SMS, WhatsApp and InApp all use the same commercial model: prepaid monthly bundles charged at the beginning of the billing period, followed by per-unit overage after the bundle is exhausted.
- SMS usage is measured in actual segments; WhatsApp usage retains country and Meta/provider category; InApp usage is measured per confirmed delivered notification, whether manual or system-generated.
- Failed or rejected sends do not consume the customer bundle unless the provider contract charges for the failed attempt and the approved tariff explicitly permits it.
- The first 1 decimal GB (1,000,000,000 bytes) of archive storage is included per community, regardless of units or residents. Each started additional GB is billed monthly.
- Country/currency offers remain unavailable until active localized Stripe prices exist and every required price is explicitly marked margin-approved.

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
- Confirm the delivery evidence for InApp messages (web push, service worker or in-portal inbox) before counting them against the bundle.
- Verify Twilio and Meta commercial rates per target country.
- Verify Hexagon DSD Stripe access before subscription/payment integration.
