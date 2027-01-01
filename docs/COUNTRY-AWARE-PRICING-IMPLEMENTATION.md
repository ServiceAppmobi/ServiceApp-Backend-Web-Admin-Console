# Country-aware provider pricing — implementation notes

## Daily Twilio source
The scheduled importer uses the official authenticated Twilio Messaging Pricing API, not a guessed CSV layout. It imports the account-specific current prices by destination country, carrier (MCC/MNC), direction and number type. Twilio documents this API at https://www.twilio.com/docs/messaging/api/pricing. The public SMSPricing.csv remains a reference/export source; its current schema was not independently verified in this environment.

## Safety
- The importer fetches and validates every configured country before opening the database transaction.
- A failed request, missing currency, unexpected country, empty rate set or invalid price aborts the import.
- It stores immutable provider snapshots and raw JSON, plus normalized rate rows. It never overwrites prior snapshots.
- It does not publish customer prices, update Stripe, or change Basic/Pro/Enterprise prices.
- The migration must be applied only to the dedicated Portal PostgreSQL database, never to the mobile database.
- GitHub Actions needs repository secrets TWILIO_ACCOUNT_SID, TWILIO_AUTH_TOKEN and PORTAL_PRICING_DB_CONNECTION before the daily schedule can run.

## Price publication
Provider rates are cost inputs, not final customer tariffs. Before a catalog item can be enabled, the commercial calculation must include all cost components (carrier/number fees, FX, failed/retry charges where applicable, taxes and allocated costs), use the configured local currency and retain at least 50% gross margin. WhatsApp Meta category tariffs, Exchange Online allocation, manual InApp delivery and archive-storage costs need separate verified source data. The importer deliberately does not infer those from SMS prices.

## Recovered production frontend findings (2027-01-01)
- The public pricing page is served from the existing S3 bucket `console-eu.serviceapp.mobi`, prefix `cennik/`. Its Vite output is a compiled React bundle; no source map or source project was present in that prefix.
- The inspected public bundle contains hard-coded BRL subscription values and labels. It does not call a pricing API and has no country selector. This means it must not be presented as country-aware until the original frontend source is recovered and the UI is connected to `GET /api/pricing/catalog`.
- The current Portal frontend is also served as compiled S3 assets under `portal-amplify/`; the GitHub Property-Manager repository available to this task contains documentation rather than editable frontend source. No production HTML, JavaScript, CSS, CloudFront behavior or cache was changed.
- The backend now exposes `GET /api/pricing/catalog` (and `/pricing/catalog`) which resolves the visitor's country and reads only enabled items from the published central PostgreSQL catalog. It returns 404 when no approved country catalog exists; it never converts or reuses another country's price.
- The country claim precedence is implemented as a resolver contract, but the new API bootstrap does not yet configure authentication or a Dynamics membership adapter. Portal tenant-country precedence therefore remains gated on wiring verified identity + CRM membership into this API; anonymous website country selection can use the manual cookie / trusted CloudFront country header.
