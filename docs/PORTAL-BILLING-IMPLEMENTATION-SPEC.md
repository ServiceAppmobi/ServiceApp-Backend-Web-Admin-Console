# Property Manager Portal — billing implementation specification

**Status:** implementation specification / not yet approved for production activation  
**Legal entity:** Hexagon Digital Service Delivery Ltd (Hexagon DSD)  
**Stripe account:** Hexagon DSD live account `acct_1Kr8f3FIDTk8pH4C`  
**Scope:** Property Manager Portal only. This specification does not apply to the ServiceApp mobile apps, AI Receptionist, or SERVICEAPP S.L.

## 1. Verified production baseline (29 December 2026)

A read-only inspection was performed against the Hexagon DSD live Stripe account.

- Nine new ServiceApp products exist and are active, all currently localized to BRL.
- Their associated prices exist, but the products' `default_price` fields are null.
- No subscription items or invoice line items matched any of the nine products / twelve listed prices.
- No live Stripe Billing Meters or meter event summaries were returned by the account analytics query.
- Existing recurring plan and communication-package prices are `licensed`, not `metered`.
- Product tax codes are null and the inspected prices have `tax_behavior=unspecified`.
- No archive-storage overage product/price was found in the inspected catalog.
- Stripe Tax settings are active. The account default is `tax_behavior=inferred_by_currency` and default tax code `txcd_10103000`; the head-office address is in Ireland.
- The only active live tax registrations returned are two Ireland registrations (standard scheme: inbound goods and small seller). No registrations for the proposed Americas markets were returned.
- Therefore the account-level tax setup is active, but it does not establish that Hexagon is registered or ready to collect tax in each Portal target country.

These findings describe Stripe records only. They do not prove that no application code references a price ID or lookup key. Before any catalog changes, search the Portal backend and deployment configuration for all existing product IDs, price IDs and lookup keys.

### Existing BRL catalog — preserve identifiers

| Purpose | Existing product | Existing price(s) | Current configuration |
|---|---|---|---|
| Basic plan | `prod_VnktC4YkrhnNTB` | `price_1Um9O6FIDTk8pH4CBrBWMmcL` (R$145/month minimum); `price_1Um9O6FIDTk8pH4Ch45ZiQ1b` (R$2.90/unit/month) | recurring, licensed |
| Pro plan | `prod_VnktmxqHTyeqvR` | `price_1Um9O7FIDTk8pH4Ciz41eIzz` (R$295/month minimum); `price_1Um9O7FIDTk8pH4CFmual4kw` (R$5.90/unit/month) | recurring, licensed |
| Enterprise plan | `prod_Vnkt9XyFL9JYKU` | `price_1Um9O8FIDTk8pH4CqqLd6od0` (R$590/month minimum); `price_1Um9O8FIDTk8pH4CC1FmQ3zA` (R$8.90/unit/month) | recurring, licensed |
| SMS 200 bundle | `prod_VnktXpz5rKwBRd` | `price_1Um9OBFIDTk8pH4Cv7lYesxB` (R$35/month) | recurring, licensed |
| SMS 1,000 bundle | `prod_VnktBGpk3uS2PB` | `price_1Um9OCFIDTk8pH4CM57SNkAy` (R$159/month) | recurring, licensed |
| WhatsApp 500 bundle | `prod_Vnkt3EIJ3ewTPW` | `price_1Um9O9FIDTk8pH4CAIlLgaRB` (R$69/month) | recurring, licensed |
| WhatsApp 2,000 bundle | `prod_Vnkt9Un7vTWhNU` | `price_1Um9OAFIDTk8pH4CyR1BTpcA` (R$249/month) | recurring, licensed |
| SMS overage | `prod_Vnku2X5GtcjAXY` | `price_1Um9ODFIDTk8pH4CDM6QBLU3` (R$0.19/unit) | one-time |
| WhatsApp overage | `prod_VnkuVBAIxXLYAc` | `price_1Um9OCFIDTk8pH4CxHjJ5pwf` (R$0.15/unit) | one-time |

The bundle products are optional fixed-quota add-ons, not evidence of usage metering. The overage prices are one-time prices; do not assume they automatically invoice monthly or that their unit prices are economically correct until cost and margin validation is complete.

## Basic trial behavior — confirmed product rule (31 December 2026)

- A new Basic trial starts automatically from the server-verified Dynamics CRM community/account creation timestamp. It lasts exactly 30 days.
- No payment method or card is required to start or use the trial.
- The Portal must display a prominent in-app popup before expiry. The first reminder appears when seven days or fewer remain; a final reminder appears when one day or fewer remains. The popup states the exact expiry date and remaining time and offers a secure card-payment action.
- The payment action opens a server-created Stripe Checkout Session for the selected community's server-resolved active country/package price. The browser never supplies a Stripe Price ID, amount, customer ID, or tenant authorization.
- If the trial expires without a successful paid subscription, the tenant moves to a suspended/billing-only state. All paid Portal features and write operations are blocked. Only authentication/session recovery, billing status, invoice/payment history, card payment/Checkout and support/contact routes remain available.
- Do not delete, hide, or make tenant documents/data inaccessible for export or statutory retention solely because the trial expired. Preserve the tenant's data while restricting application functionality.
- A verified Stripe webhook confirming an active paid subscription restores full access. A browser redirect from Checkout is not proof of payment.
- The popup must continue to be shown on subsequent Portal visits until payment succeeds or the tenant is suspended; the expired-state payment prompt remains visible while access is restricted.
- A trial must not be restarted by repeated login, community selection, browser storage reset, or changing the client clock. Store the immutable start/end timestamps and derive the decision on the server.

The API's pure policy implementation is `PortalTrialPolicy`; tests cover the no-card start, seven-day and one-day reminders, expiry suspension, and active-subscription restoration. This policy is not yet a substitute for wiring authenticated tenant status, CRM creation timestamps, Stripe Checkout, signed webhooks, and server-side entitlement enforcement.

## 2. Commercial model

### Tenant and subscription boundary

- One independently billed subscription per community / HOA tenant.
- Each subscription is associated with exactly one legal customer record, country, billing currency, approved catalog version, package and unit count.
- A tenant cannot change its country, currency, Stripe customer or price by sending client-side values. Resolve these server-side from the verified tenant and billing profile.
- Basic trial: 30 days from the tenant/account creation timestamp, not from first login or first property activation. Trial eligibility and start/end timestamps must be immutable audit facts.
- Residents are unlimited in all packages.
- The package includes 250 MB of document archive storage per billable unit. Storage above the included allowance is separately billable according to an approved local tariff.

### Package entitlements

| Capability | Basic | Pro | Enterprise |
|---|---|---|---|
| Resident accounts | Unlimited | Unlimited | Unlimited |
| Included archive | 250 MB/unit | 250 MB/unit | 250 MB/unit |
| Email notifications | Included | Included | Included |
| System InApp notifications | Free | Free | Free |
| Manual InApp notifications | Billable on confirmed delivery | Billable on confirmed delivery | Billable on confirmed delivery |
| Community notices, documents, requests | Included | Included | Included |
| Basic calendars and reservations | Included | Included | Included |
| Finance, arrears and payment reminders | — | Included | Included |
| Advanced reservations, fees, suppliers and maintenance | — | Included | Included |
| Parcels, visitors and QR access | — | Included | Included |
| Automation and AI allowance | — | Standard allowance | Higher allowance |
| Multi-property / portfolio dashboard | — | — | Included |
| Advanced roles, audit trail, analytics and API | — | — | Included |
| Support | Standard | Standard | Priority |

Exact feature flags, AI quotas and support response commitments must be defined in the versioned entitlement catalogue before code enforcement.

### Price calculation

- Resolve country + currency + package + effective date on the server.
- Monthly subscription amount = approved package minimum + approved per-unit amount × billable unit count, with the approved quantity discount applied according to the agreed tier schedule.
- The existing BRL minimum and per-unit price pairs are compatible with a two-line subscription model (minimum line + per-unit line), but they must not be changed or attached to customers until the commercial calculation and application usage are confirmed.
- Quantity discounts currently proposed for review (not approved for sale): 1–50: 0%; 51–100: 5%; 101–250: 8%; 251–500: 12%; 501–1,000: 15%; 1,001–2,500: 18%; 2,501–5,000: 20%; above 5,000: individually quoted.
- If an annual prepayment discount is approved, total combined discount must be capped at the commercially approved ceiling and margin-tested.
- Prices must be localized by country and billing currency. Do not convert a single USD/EUR base price at checkout. Country-specific products/prices must use the customer's invoicing language and approved local tax display treatment.
- The previously drafted country price matrix is a proposal only. It is not approved Stripe catalogue data and must not be published without commercial approval.

## 3. Usage and notification billing

### Chargeable units and confirmation rules

| Channel / usage | Customer billing rule | Required evidence |
|---|---|---|
| Email | Included in subscription; no per-message customer charge | Provider accepted/sent status; retain provider cost |
| System / automatic InApp | Free | System source classification |
| Manual InApp | Billable only when actually delivered to the resident | Delivery/read/inbox-availability confirmation according to the agreed product definition |
| SMS | Billable by actual SMS segments, not API calls or recipient count | Provider message ID, segment count and accepted/delivery status |
| WhatsApp | Billable by applicable message/template category and actual provider charge rules | Provider message ID, category, country, accepted/delivery status |
| Archive storage | 250 MB per billable unit included; bill only measured excess | Monthly storage snapshot with tenant, unit entitlement and measured bytes |

Do not bill a failed or rejected send unless the provider contract demonstrably charges for that failure. Record actual provider cost separately from customer billable amount. Never bill a request merely because the Portal invoked a send function.

### Usage ledger

Persist one immutable ledger entry per billable event/component, with at least:

- tenant/community ID, unit/property scope where relevant;
- logical operation ID and tenant-scoped idempotency key;
- channel, source type, provider, provider message/event ID and provider status;
- quantity and unit (SMS segment, WhatsApp category, delivered InApp, bytes/GB-month);
- event time, accepted time, delivered time and failed time;
- actual provider cost and cost currency;
- billable amount and billable currency;
- included allowance consumed, overage quantity and allowance period;
- country, catalog/pricing version and price/lookup key used;
- subscription ID, invoice ID and reconciliation status.

Enforce database uniqueness for (tenant_id, idempotency_key) and for the logical operation + billable component. A provider callback must be idempotent. Retries must return the original operation and must not create another send or usage charge.

### Monthly usage close

- Use the tenant's agreed billing timezone and a deterministic calendar-month cutoff.
- On the final calendar day, close the period after a documented provider-event reconciliation grace window; do not silently omit late delivery callbacks.
- Calculate billable usage from ledger entries and storage snapshots, not from client counters.
- Reconcile provider usage/cost and tenant ledger before finalizing the invoice.
- Create one itemized monthly invoice per community, showing package minimum, unit charge, discount, storage overage, SMS, WhatsApp and manual InApp separately.
- Collect automatically using the saved payment method when the customer has authorized recurring off-session collection.
- Persist invoice/payment status and synchronize it to the Portal using verified Stripe webhooks.
- Handle payment failures with configurable retries, customer notifications, grace period, restricted entitlements and eventual suspension rules. Never delete tenant data or block statutory document access solely due to a failed payment.

## 4. Stripe implementation model

### Subscriptions

- Use one Stripe Customer per community billing entity and one subscription per community.
- Use recurring licensed prices for known fixed quantities such as the number of units. Licensed usage is appropriate for the fixed unit count; it is not the mechanism for variable message/storage consumption.
- Use a separate recurring metered price for each variable usage dimension where Stripe Billing Meters are selected and supported. Each price must reference its corresponding meter.
- Keep fixed package entitlement and usage-based charges distinct on invoice lines.
- Use idempotency keys for customer, subscription, invoice item and payment operations.
- The Portal database remains the source of tenant entitlement and operational usage facts; Stripe is the payment/invoice system of record for payment state. Reconcile both sides.

### Billing Meters

The live Hexagon account currently returned no Billing Meter records or meter event summaries. Proposed event dimensions to implement after approval:

1. `portal_sms_segments` — aggregate actual billable SMS segments.
2. `portal_whatsapp_billable_messages` — include category/country dimensions needed by the approved tariff.
3. `portal_manual_inapp_delivered` — count confirmed billable manual InApp deliveries.
4. `portal_archive_overage_bytes` — record measured bytes above the included tenant allowance, with an explicit period and conversion rule.

Do not create meters until event names, customer mapping, aggregation formula, unit definition, pricing, idempotency and webhook reconciliation are agreed. Stripe meter events must be emitted only from the trusted backend after the corresponding usage ledger transaction is committed. Never accept browser-reported usage.

### Tax

- The live Stripe Tax settings object is active. Its account defaults are `tax_behavior=inferred_by_currency` and `tax_code=txcd_10103000`. The registered head office is in Ireland.
- Two active Ireland registrations were returned: standard / inbound goods and standard / small seller. No registrations for the proposed Americas launch countries were returned.
- The default tax code is an account default, not proof that it is the correct tax classification for every Portal service. Confirm the correct SaaS/service tax code with the tax adviser before relying on it.
- Confirm the actual tax registration position for each target country before enabling local sales. Stripe records a registration; it does not register Hexagon with a tax authority.
- Set an explicit tax behavior and correct product tax code for each localized product/price, unless a deliberate account default is approved for that jurisdiction. Prices currently have `tax_behavior=unspecified`; do not assume the account setting automatically resolves all cases.
- Decide separately whether each country price is tax-inclusive or tax-exclusive and make checkout, invoice and Portal display consistent.
- Enable automatic tax only after customer address collection, tax registrations and supported-country configuration are verified. Stripe tax calculation is not a substitute for registration or filing obligations.
- Do not copy the tax code from unrelated legacy EUR products.

### Webhooks and recovery

Handle and verify signatures for at least subscription lifecycle, invoice finalized/paid/payment failed/voided, payment intent success/failure, customer payment method changes and relevant meter/usage reconciliation events. Persist webhook event IDs before processing and make handlers idempotent. Use an inbox/outbox pattern and periodic reconciliation so missed webhooks cannot permanently desynchronize Portal entitlement.

## 5. Portal integration and security requirements

- Keep the Portal backend and mobile backend isolated. Do not change iOS/Android APIs, mobile authentication, mobile payment flows, AI Receptionist, or the SERVICEAPP S.L. Stripe account.
- All Stripe operations for this Portal must use the Hexagon DSD account only.
- Stripe secret keys remain in the approved AWS secret store; never commit them or expose them to the browser.
- The server resolves customer, price, quantity, discount, tax and currency. Never trust a browser-supplied amount, price ID, Stripe customer ID or tenant ID.
- Verify webhook signatures and replay protection.
- Use transactional outbox/inbox, idempotency and immutable audit events.
- Apply tenant authorization to every billing and usage endpoint.
- Provide a tenant billing view with package, units, included archive, usage-to-date, estimated charges, invoices, payment method and payment status.
- Provide an operator view for reconciliation, failed payments, usage anomalies and country/catalog enablement.
- Country enablement defaults to disabled until pricing, tax, provider costs and payment collection are approved.

## 6. Required implementation sequence

1. **Repository and runtime audit (read-only):** inspect current Portal source, persistence, authentication, deployment and secret configuration; locate all Stripe IDs/lookup keys and any existing billing code. Do not change infrastructure.
2. **Commercial catalogue approval:** confirm country list, local currencies, package minimums, per-unit rates, quantity discounts, annual discount, SMS/WhatsApp/InApp tariffs, archive-overage rate and tax display rules.
3. **Provider cost and margin model:** validate actual SMS segments, WhatsApp categories, manual InApp delivery costs, archive storage cost, Stripe fees, FX and taxes. Demonstrate target gross margin by country/package.
4. **Stripe test-mode design validation:** create test-only products/prices/meters after the catalogue is approved; test subscriptions, metering, monthly close, tax, invoice line items, retries and webhook replay.
5. **Backend implementation:** implement ledger, meter event dispatch, monthly aggregation, invoice reconciliation and Portal UI behind disabled country/feature flags.
6. **Production readiness review:** verify code references, account identity, tax setup, webhook endpoint, secrets, monitoring, recovery, support and rollback plan.
7. **Explicit production approval:** only then create/activate approved live objects and enable one pilot community. Expand country by country after reconciliation.

## 7. Decisions still required before production writes

The following cannot safely be inferred from the current Stripe catalogue:

- approval or replacement of the BRL minimum/per-unit amounts;
- final country launch list and localized price table;
- quantity discount tiers and whether annual prepayment is offered;
- SMS tariff per segment and treatment of failed/undelivered messages;
- WhatsApp rates by category, country and provider cost;
- manual InApp charge unit and exact definition of delivery;
- archive overage unit (GB-month or another unit), rounding and rate;
- country-by-country tax registration, tax code and inclusive/exclusive treatment;
- final month-end timezone and provider callback grace period;
- failed-payment retry, grace-period and suspension policy.

**No production Stripe products, prices, meters, subscriptions, tax settings, webhooks, backend code or deployments are changed by this specification.**
