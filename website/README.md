# Public website country pricing extension

This script is a progressive enhancement for the existing ServiceApp public pricing page. It preserves the existing React application and Premium Blue design.

## Integration

1. Upload `website/country-pricing.js` to the existing static-site bucket as `assets/country-pricing.js`.
2. Preserve the current `index.html` asset hashes and add this script tag immediately before `</body>`:

   `<script defer src="/assets/country-pricing.js"></script>`

3. Confirm the production API route reaches the dedicated Portal API before enabling the script. The current documented CloudFront `/api/*` route points to the existing Lightsail origin; do not change that route without a reviewed cutover plan and explicit approval.
4. After the API cutover is approved, invalidate the existing CloudFront distribution for `/index.html` and `/assets/country-pricing.js`.

The extension reads country resolution from `GET /api/pricing/country`, persists a deliberate selection through `POST /api/pricing/country`, and loads only approved and published local tariffs from `GET /api/pricing/catalog`. It does not call an external IP-geolocation service. The trusted CloudFront viewer-country header is the default geo-IP source; the visitor can always select a country manually, and the secure HttpOnly cookie preserves the selection.

The extension hides hard-coded legacy price values and displays only rows returned by the central PostgreSQL catalogue. If no approved local tariff exists, it shows a clear unavailable message rather than converting or reusing another country's price.

## Portal integration remains separate

The Portal must resolve country from the authenticated community's verified Dynamics CRM billing profile/membership, not from visitor IP or a browser-selected country. The API bootstrap currently has no production authentication and CRM membership adapter wired, so the Portal UI must not be switched to this endpoint until that identity contract is connected and tested.

## Production safeguards

- No static website assets, CloudFront behavior, DNS or production route are changed by this source file.
- The API must be deployed and reachable before this script is uploaded.
- Prices must exist in the central catalogue with verified cost completeness, approved tax treatment, at least 50% gross margin and a linked Stripe Price ID before the backend will expose them.
