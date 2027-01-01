# Country-aware provider pricing — implementation notes

## Daily Twilio source

The primary daily job runs inside the dedicated Portal API service. It downloads Twilio's public SMS pricing CSV from:

`https://assets.cdn.prod.twilio.com/pricing-csv/SMSPricing.csv`

Twilio confirms that this public CSV is updated daily. The importer validates the CSV header, country codes, prices, row shape and minimum country coverage before opening a database transaction. An unknown schema or incomplete feed is rejected and the last successful snapshot remains unchanged.

For local currency candidates, the job fetches daily reference FX rates from Frankfurter's no-key API (`https://api.frankfurter.dev/v2/rates`). Missing FX pairs do not produce a local draft price.

An optional manual supplemental importer uses Twilio's authenticated Pricing API to capture account-specific current prices by destination country, carrier (MCC/MNC), direction and number type. It is manual-only and is not part of the daily schedule; it requires repository secrets `TWILIO_ACCOUNT_SID`, `TWILIO_AUTH_TOKEN` and `PORTAL_PRICING_DB_CONNECTION`.

## Cost calculation and publication safeguards

- The daily CSV + FX import stores immutable provider-rate and FX evidence in the dedicated Portal PostgreSQL database.
- It calculates a provisional cost-plus draft for each imported outbound SMS rate using the configured draft gross margin (default 60%; never below 50%) and rounds the candidate up to the local currency's minor unit.
- These candidates are explicitly marked `pricing_status=draft` and `cost_completeness_status=incomplete`. The current cost inputs do not yet include every carrier surcharge, sender/number allocation, failed/retry fee, volume/custom discount, Stripe fee and other allocated cost. They must not be sold or displayed.
- The customer-facing `GET /api/pricing/catalog` endpoint returns only prices with verified complete costs, an approval timestamp, a Stripe Price ID and `pricing_status=published`.
- A failed provider or FX request never overwrites the last successful source snapshot. No Stripe object is written or changed by the importer.

WhatsApp is a separate cost model: Twilio platform charges and Meta's destination/category rates (marketing, utility, authentication and service) must be imported and modelled separately. The SMS CSV does not provide those WhatsApp costs. Email/Exchange Online, manual InApp delivery and archive-storage costs also require their own verified source inputs.

## Database and isolation

- Migrations `003_country_pricing_catalog.sql` and `004_service_price_catalog.sql` are for the dedicated Portal PostgreSQL database only.
- The daily API worker uses the injected `PORTAL_DB_CONNECTION` secret and a PostgreSQL advisory lock so only one running API replica performs the scheduled import.
- The schema retains raw provider rows, FX source dates, hashes and sync history.
- No migration has been executed by this code change. It must be applied using the separate migration identity after the Portal DB owner/runtime grants are verified.
- Never apply these migrations to the mobile SQL Server database.

## Website and Portal integration

- The public website extension now calls `GET /api/pricing/catalog`, displays only centrally published prices, and hides hard-coded legacy prices rather than showing another country's amount.
- The extension does not send the visitor's IP address to an external geolocation service. It uses the trusted CloudFront viewer-country header where available and a persistent manual country selection otherwise.
- The recovered public website and Portal production frontends are compiled S3 bundles; editable React source was not present in the inspected repositories. The extension has not been uploaded and no production HTML, JavaScript, CSS, CloudFront behavior or cache was changed.
- The Portal must resolve country from authenticated community billing data verified through Dynamics CRM membership. It must never use a resident's IP address as the community billing country. The new API bootstrap still needs its authentication and Dynamics membership adapter wired before the Portal UI can use it.
- The current documented CloudFront `/api/*` route still points to the existing Lightsail origin. Do not change routing or deploy the new API to production until a reviewed cutover plan and explicit approval are in place.
