# Americas market rollout and unit-economics policy

**Status: required commercial gate for every country launch.** This policy defines pricing and launch controls. It does not authorize changes to existing mobile products, prices, payment flows, or production Stripe accounts.

## 1. Rollout sequence

1. Initial launch markets: Brazil and Mexico.
2. Expand only after the initial markets demonstrate positive contribution: then the remaining countries of South America, Central America, and North America.
3. Each country is a separate commercial market with its own approval, localized catalog, currency, tax treatment, payment-cost assumptions, and operating-cost model.

## 2. Localized pricing

- Price services, subscriptions, add-ons, and fees in the customer's local currency wherever supported.
- Do not derive a country's customer price solely by converting a EUR or USD base price.
- Set country-specific price points using local purchasing power, competitor context, willingness-to-pay evidence, local tax rules, and the full cost to serve.
- Keep prices and currency rules in a versioned, country-aware catalog; do not scatter country prices or currency conversion logic through UI code.
- Store monetary amounts as integer minor units with an explicit ISO currency code. Never use floating-point values for money.
- Record effective date, country, currency, tax treatment, price version, and payment provider/account for each commercial price.
- Currency conversion may support internal reporting, but must not silently change the customer's contracted local price.

## 3. Mandatory per-country profitability test

A country cannot launch or continue selling at a price unless the approved model demonstrates positive contribution after all attributable costs.

Net revenue excluding collected taxes, less:
- payment processing, FX, payout and refund fees;
- provider/platform transaction costs and chargebacks;
- variable infrastructure, messaging, telephony and third-party API usage;
- customer support and operational handling;
- promotions, discounts, credits and partner commissions;
- attributable acquisition cost (CAC), using a documented payback period;
- local compliance, invoicing and tax administration costs;
- a reasonable allowance for refunds, fraud, bad debt and FX volatility.

The result must be positive. Also evaluate gross margin, contribution margin, CAC payback, retention/churn (for subscriptions), and expected support burden. Taxes collected on behalf of authorities are not revenue.

## 4. Launch gates and safeguards

Before activating a country: confirm supported local currency and payment rails for the correct legal entity; verify local indirect taxes, invoicing, consumer rules, recurring-payment, cancellation/refund and sector-specific requirements; obtain actual provider fees and payout/FX assumptions; model conservative, base and upside demand; approve a minimum price and minimum contribution threshold for every sellable item; verify discounts, trials and coupons cannot create unapproved negative contribution; add country-level reporting and alerts. Keep the country disabled until all checks are signed off.

## 5. Ongoing country controls

- Review realized unit economics monthly during launch and at least quarterly thereafter.
- Recalculate when processor fees, tax rules, FX, infrastructure costs, CAC, churn or local prices materially change.
- Pause new sales in a country or product if measured contribution becomes negative; honor existing legal and customer obligations while remediation is assessed.
- Do not subsidize one country's losses with another country's profits unless an explicit, time-limited investment decision is separately approved. Default: no loss-making markets and no hidden cross-subsidy.
- Keep an audit trail of price changes, approvals, assumptions and effective dates.

## 6. Legal-entity and project boundaries

For Property Manager Portal transactions, the merchant/payment account must be the Stripe account belonging to Hexagon Digital Services Delivery Ltd (Hexagon DSD), never SERVICEAPP S.L. No Portal products, prices, subscriptions, payment intents or webhooks may be created under SERVICEAPP S.L.

This document does not authorize changes to the existing ServiceApp mobile application's prices, products, payment rails, backend, databases, iOS or Android. Any mobile-app country pricing change requires a separate scoped implementation and verification against its existing commercial/payment rules.

## 7. Engineering requirements

The Portal backend should support country and currency as explicit catalog dimensions; versioned price records with effective dates; tax-inclusive/exclusive display rules configured per product and jurisdiction; server-side price resolution (never trust browser-supplied amounts); server-side payment-provider account/legal-entity binding; idempotent payment and subscription operations; audit events for price, tax, country eligibility and payment decisions; country enablement controls defaulting to disabled until approval; and reporting of revenue, taxes, processor costs, refunds, variable costs, CAC allocation and contribution margin by country and product.

Do not implement guessed tax rates, unsupported currencies, fabricated processor fees, or unverified market prices. Populate the catalog only from approved country-specific commercial and legal inputs.
