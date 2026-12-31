# Portal Stripe catalogue and billing integration

**Implementation branch:** `feature/portal-stripe-catalog-entitlements-v2`  
**Stripe account:** Hexagon DSD only (`acct_1Kr8f3FIDTk8pH4C`)  
**Scope:** Property Manager Portal only. No ServiceApp mobile, iOS/Android, AI Receptionist or SERVICEAPP S.L. changes.

## Implemented in this branch

- Live Stripe catalogue reads verify the Stripe account ID before reading prices.
- Subscription catalogue uses active products and active monthly prices whose product currency matches the actual Stripe price currency.
- Portal subscription quotes use the per-property monthly price only. Legacy minimum-price objects are not included: Portal subscriptions have no minimum monthly fee.
- Package entitlements are centralized for Basic, Pro and Enterprise.
- CRM country-package field mapping is centralized:
  - Basic: `new_basic2`
  - Pro: `new_profesional2`
  - Enterprise: `new_enterprise2`
  - Only CRM Yes/Tak/true/1 enables a package; No/Nie, null and unknown values fail closed.
- Add-on catalogue reads are country/currency-specific. Legacy BRL communication products are mapped to Brazil only; they are never reused for another country.
- An add-on is purchasable only when the country has a complete local Stripe price set and **every** required price has `margin_approved=true` in product metadata.
- Bundle consumption and overage quantities are calculated centrally.
- Archive storage includes exactly 1 decimal GB (1,000,000,000 bytes) per community, independent of units and residents. Each started extra GB is billed monthly.
- All delivered InApp notifications (manual and system), SMS and WhatsApp use the same prepaid monthly bundle model; overage begins only after the bundle is exhausted. SMS counts segments; WhatsApp retains country/category; InApp counts confirmed delivered notifications.
- Added PostgreSQL migration `003_portal_storage_allowance.sql` for the per-community allowance and monthly storage snapshots. It is not applied to any database.

## Read-only API surface

- `GET /api/billing/catalog` — active localized Basic/Pro/Enterprise prices.
- `POST /api/billing/quote` — server-derived monthly subscription quote.
- `GET /api/billing/services?country=BR&currency=BRL` — four add-on services and their availability status for a country/currency.
- `GET /api/billing/entitlements?package=pro` — versioned package entitlements.

These endpoints expose catalogue/quote data only. The add-on endpoint deliberately returns `checkoutEnabled=false`. No browser-supplied price, amount or Stripe customer is accepted for a payment operation.

## Current live Stripe catalogue gaps

The existing communication products in Hexagon DSD have only BRL prices and legacy metadata (`profile`, `serviceapp_sku`). They do not yet have explicit margin approval. They are therefore recognized as Brazil-only catalogue entries but remain unavailable for checkout.

No complete InApp prepaid bundle/overage prices or storage extra-GB monthly prices were found. Singapore and Hong Kong currently have subscription prices but no localized add-on prices. Other countries must likewise have local prices for each add-on before it is offered.

Required product metadata for new localized add-on prices:
- `portal_service`: `sms`, `whatsapp`, `inapp` or `storage`
- `country_code`: ISO 3166-1 alpha-2
- `billing_model`: `prepaid_monthly_bundle`, `per_unit_overage` or `monthly_per_unit`
- `usage_unit`: `segment`, `message`, `delivered_notification` or `GB`
- `bundle_quantity`: bundle quota for prepaid bundles
- `margin_approved`: `true` only after country/provider/Stripe/tax costs and gross margin have been verified

## Remaining production integration gates

This branch does **not** claim that end-to-end live billing is active. The backend repository currently has no completed Portal authentication/membership adapter, Dynamics CRM Web API adapter, configured Portal PostgreSQL runtime, provider dispatch/outbox, Stripe Checkout/subscription mutation, monthly usage close/invoice-item writer, or Stripe webhook inbox processor.

The country-package mapping policy is ready, but the API must obtain the actual country field values from Dynamics CRM server-side before showing package selection or authorizing use. It must not accept CRM availability from the browser.

The storage migration and billing ledger must be applied only to the dedicated Portal PostgreSQL database after its ownership and runtime role are verified. No mobile database may be used.

Before production checkout or usage charging:
1. complete CRM country lookup and Portal tenant authentication/membership;
2. connect the dedicated Portal PostgreSQL database and apply reviewed migrations;
3. configure real Twilio/Meta/InApp delivery adapters and idempotent usage ledger writes;
4. create approved localized add-on prices in the Hexagon DSD account, including margin metadata;
5. implement invoice close/reconciliation and verified Stripe webhooks;
6. complete automated and staging integration tests, then obtain explicit production deployment approval.

No production Stripe customer, subscription, invoice, payment, webhook, tax setting, database or AWS deployment was changed by this branch.
