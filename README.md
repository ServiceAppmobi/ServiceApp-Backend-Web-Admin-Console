# ServiceApp Website & Property Manager Backend

Dedicated backend for:
- the public ServiceApp website (`serviceapp.mobi`, including its web/admin console where explicitly in scope);
- the Property Manager portal (`serviceapp.mobi/portal/`).

## Hard isolation boundary
This service is NOT the mobile-app backend. It must not serve or modify iOS/Android APIs, mobile authentication, mobile order/payment flows, AI Receptionist, or the SERVICEAPP S.L. Stripe account.

All Property Manager commercial transactions belong to Hexagon Digital Services Delivery Ltd (Hexagon DSD) and its Stripe account. Never create or use Property Manager products, prices, subscriptions, or payment intents under SERVICEAPP S.L.

## Runtime direction
- ASP.NET Core / .NET 10.
- AWS region: eu-west-2.
- Separate service identity, deployment pipeline, configuration, secrets, and API hostname from the mobile API.
- Reuse existing AWS infrastructure only after its ownership and data dependencies are verified. Do not silently attach this service to the mobile ECS service or mobile database.
- No production deployment is performed by this repository bootstrap.

## Initial implementation
The first increment is a minimal, non-mutating API shell with liveness/readiness endpoints and explicit browser-origin policy. Business endpoints, authentication, persistence, billing, notifications, and integrations are added only after the website/portal source contracts and existing infrastructure are inspected.

## Security
Secrets are supplied at runtime through an approved secret store; never commit credentials, tokens, connection strings, Stripe keys, Twilio credentials, or personal data.
