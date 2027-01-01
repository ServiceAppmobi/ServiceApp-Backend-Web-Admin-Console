# Public website country pricing extension

This script is a progressive enhancement for the existing ServiceApp public pricing page. It does not replace the React application or its Premium Blue design.

## Integration

1. Upload `website/country-pricing.js` to the existing static-site bucket as `assets/country-pricing.js`.
2. Preserve the current `index.html` asset hashes and add this script tag immediately before `</body>`:

   `<script defer src="/assets/country-pricing.js"></script>`

3. Invalidate the existing CloudFront distribution for `/index.html` and `/assets/country-pricing.js`.

The extension waits for the existing `#planos` section, adds a country selector using the same Tailwind/Premium Blue styles, saves selection through the API's secure HttpOnly cookie endpoint, and reloads the page. It first uses the API's country resolution (CloudFront viewer country or existing cookie), then falls back to IP country lookup. The saved country is reused on subsequent visits.

The extension reads `/api/billing/catalog`, which must return the country-filtered Stripe catalogue. If the selected market has no published subscription price, it hides legacy fallback BRL amounts rather than showing the wrong currency. It also renders the current prepaid SMS/WhatsApp bundle prices when available.

## Important

- The current static site source bundle is maintained in S3, not in this repository. Do not overwrite its current JS/CSS assets.
- Deploy this extension only after the country-aware `/api/billing/catalog` handler is deployed.
- This script changes only the public pricing page; Portal tenant country is resolved separately from Dynamics CRM membership and must not be overridden by IP.
