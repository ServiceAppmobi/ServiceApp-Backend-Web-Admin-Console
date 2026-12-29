# Website and Property Manager backend architecture

## Scope and isolation
This backend serves only the public ServiceApp website and Property Manager portal. It is not the mobile-app API and must not share its deployment service, mobile database, mobile auth tokens, or mobile payment flows.

The current CloudFront configuration sends `/api/*` to Lightsail instance `serviceapp-unified-prod`. This is an observed existing route, not approval to deploy the new backend there. The ECS service `serviceapp-net10-mobile-api-parallel` is explicitly out of scope.

## Deployment boundary
- Dedicated .NET 10 API project and repository.
- Dedicated ECS service/task definition, target group, runtime role, secrets, logs, alarms and deployment pipeline must be provisioned as a separate stack after infrastructure review.
- Region: eu-west-2.
- Do not change CloudFront origins/behaviors, DNS, Lightsail, mobile ECS, or production data until the new service passes integration tests and a cutover plan is approved.
- Do not create a second database until existing data ownership and the Portal data model are inspected. The Portal must have a logically isolated schema/database and credentials unavailable to mobile workloads.

## Legal entity and payment boundary
All Website/Property Manager commercial transactions belong to Hexagon Digital Services Delivery Ltd (Hexagon DSD). Only the Hexagon DSD Stripe account may be used. The Hexagon DSD live account has now been connected and verified for read access in ChatGPT (Stripe account `acct_1Kr8f3FIDTk8pH4C`). The separate SERVICEAPP S.L. Stripe account is not authorized for this product. Production Stripe writes, customer billing and payment operations remain gated on approved localized pricing, tax configuration, application integration and explicit production-readiness approval.

## Functional modules (planned)
1. Identity, organizations, properties, units, memberships and roles.
2. Portal business APIs and persistence.
3. Subscription entitlements and 30-day Basic trial anchored to account creation timestamp.
4. Billing ledger and usage metering.
5. Notification dispatch (manual InApp billable; system InApp free; email included in subscription; SMS/WhatsApp usage-based after country-specific cost/pricing approval).
6. Provider adapters and webhook inbox/outbox with idempotency.
7. Audit log, exports and operational reporting.

## Notification and usage invariants
- The send operation and usage ledger are coordinated through a transactional outbox.
- Each logical send has a tenant-scoped idempotency key with a unique database constraint.
- Retries with the same key return the existing operation and never create another provider send or billable usage row.
- Usage is recorded once only after provider acceptance/confirmation, with provider message ID and status.
- Manual InApp is billable; system/automatic InApp is not.
- Email usage and actual provider cost are tracked, but customer billable amount is zero because email is included in subscription.
- SMS units are segments; WhatsApp billing separates message/template categories and relevant Meta/provider fees.
- No hard-coded local prices until provider cost, carrier/Meta fees, FX, taxes and approved margin are known.

## Security
- Authentication and tenant authorization are required for every business endpoint.
- No client-supplied tenant ID is trusted without membership authorization.
- Secrets are runtime-injected from an approved secret manager.
- Logs must not contain message bodies, credentials, card data or unnecessary personal data.
- Webhooks require signature verification, replay protection and idempotent event processing.
