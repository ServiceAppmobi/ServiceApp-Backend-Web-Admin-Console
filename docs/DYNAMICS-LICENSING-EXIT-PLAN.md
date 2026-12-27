# Dynamics CRM exit and licensing-safe Portal architecture

**Status: discovery required; no Dynamics tenant has been inspected yet.** The current connected tools do not expose a Dynamics 365 / Dataverse read connector, and no CRM export or metadata package is present in this repository. Do not claim that the CRM schema, tables, relationships, or licensing plan have been verified.

## Objective

Build the Website and Property Manager backend as an independently operated product, minimizing recurring Microsoft licensing dependencies without bypassing Microsoft licensing terms. The mobile app backend and mobile database remain out of scope.

## Critical licensing finding

A middleware API, pooled service account, service principal, cache, data export, or copying Dataverse data into PostgreSQL does **not** by itself eliminate Dynamics/Power Platform licensing obligations for users who access Dynamics data or functionality indirectly. Microsoft's multiplexing guidance explicitly says that indirect access and pooling do not reduce licensing requirements. External-user exceptions are limited and do not generally authorize using Dynamics 365 application interfaces as an outsourced business service.

References:
- https://www.microsoft.com/licensing/guidance/Dynamics-365
- https://www.microsoft.com/licensing/guidance/multiplexing
- https://learn.microsoft.com/en-us/power-apps/maker/data-platform/data-platform-restricted-entities

A licensing review must classify the actual Dynamics product/SKU, Dataverse tables (restricted vs unrestricted), user types (employees, contractors, residents, owners, external customers), access patterns, and existing contract. Obtain written confirmation from the Microsoft licensing reseller or counsel before continuing any Dynamics-backed portal access. Do not implement a pooled account as a licensing workaround.

## Recommended target: decouple the Portal from Dataverse

The durable way to avoid per-Portal-user Dynamics licensing is to stop using Dynamics/Dataverse as the Portal's live data store and stop exposing Dynamics data/functions to Portal users. Instead:

1. Export/migrate the Portal's required business data through an authorized, licensed administrator/export process.
2. Build an independent PostgreSQL data model owned by the Portal backend.
3. Make the Portal backend the system of record for Portal operations and the relevant customer/property data after a controlled cutover.
4. Keep Dynamics only for separately licensed internal workflows, if still needed. If internal staff need CRM, they continue using properly licensed CRM seats.
5. Where ongoing synchronization is genuinely required, assess licensing for that exact sync and downstream use before enabling it. A copy does not automatically make downstream use license-free.
6. Maintain tenant-scoped IDs and a migration crosswalk from legacy CRM GUIDs to Portal IDs. Do not expose CRM identifiers as authorization tokens.

This approach may remove the need for Dynamics licenses for Portal users only after the Portal is genuinely independent and the licensing position is confirmed. It does not erase existing Microsoft subscriptions or the need to license internal Dynamics users.

## Proposed data ownership

| Domain | Target owner |
|---|---|
| Organizations / communities / properties / units | Portal PostgreSQL |
| Resident and owner profiles needed by Portal | Portal PostgreSQL |
| Memberships, roles and invitations | Portal PostgreSQL |
| Portal cases, announcements, proposals, votes and messages | Portal PostgreSQL |
| Shared-facility calendars, availability and bookings | Portal PostgreSQL |
| Audit trail, consent, exports and portal settings | Portal PostgreSQL |
| Legacy CRM IDs and migration lineage | Portal PostgreSQL (restricted integration metadata) |
| Legacy sales/service CRM workflows | Dynamics only if retained and licensed |
| Files | S3-compatible object storage with tenant-scoped keys and authorization; migrate from SharePoint only after file ownership and licensing review |

Do not create a shadow copy that is continuously synchronized from Dynamics and then present it as a licensing workaround.

## Security baseline

- PostgreSQL with tenant_id on every tenant-owned row, composite foreign keys including tenant_id, and Row-Level Security (RLS) using a transaction-scoped tenant context.
- Application database role must not own tables or have BYPASSRLS. Use FORCE ROW LEVEL SECURITY; separate migration/owner role from runtime role.
- Resolve tenant membership server-side from authenticated identity. Never trust a tenant ID, community name, or CRM GUID supplied by the browser.
- Tenant-scoped uniqueness, foreign keys, idempotency keys, audit events and object-storage authorization.
- Deny-by-default authorization and automated cross-tenant negative tests for every module.
- Use OIDC authentication with an independently selected identity provider; do not assume Entra ID is free or required. Compare self-hosted options (e.g. Keycloak) against operational cost and security requirements.
- Secrets in AWS Secrets Manager or equivalent; encryption in transit/at rest, backups, restore drills, retention controls and security monitoring.

## Migration and cutover sequence

1. **Discovery (read-only):** identify exact Dynamics product (online Dataverse vs on-premises), environment URL/region, entities/tables, columns, relationships, alternate keys, plugins, workflows, flows, business rules, security roles, attachments, SharePoint dependencies, integrations, volumes, retention, and API limits.
2. **Licensing assessment:** map all internal and external access paths and classify Dataverse restricted tables. Obtain written licensing interpretation.
3. **Export and data profiling:** authorized export; preserve GUIDs, relationships, ownership, timestamps, consent, audit requirements and attachment references. Identify duplicates and incomplete relationships.
4. **Schema design:** normalize into PostgreSQL, tenant isolation, migrations, constraints and RLS.
5. **Import rehearsal:** run repeatable, idempotent imports in a non-production environment; reconcile counts, relationships, files and checksums.
6. **Parallel validation:** compare Portal read models and business rules without exposing production writes.
7. **Cutover:** freeze legacy writes for agreed window, final delta import, switch Portal API, monitor and maintain rollback plan.
8. **Decommission or retain Dynamics:** only after internal business owners confirm which workflows still require it and the licensing/retention consequences are understood.

## What is needed to perform the actual CRM audit

Provide one of:
- a sanitized Dataverse solution export / metadata package (entities, columns, relationships, security roles, flows/plugins; exclude secrets and unnecessary personal data); or
- a read-only, authorized Dynamics/Dataverse connection with metadata and data-read permissions; or
- an authorized schema/data dictionary export.

Do not send passwords, client secrets, access tokens, or production personal-data dumps in chat. Prefer a sanitized metadata export first.

## Implementation boundary

The existing .NET 10 repository skeleton remains the target API. Do not connect it to the mobile database `izarzadcaprod2`, do not deploy it to the mobile ECS service, do not alter production CloudFront/DNS, and do not create or change Stripe products until the Hexagon DSD Stripe account is verified. Implement the independent Portal schema and modules after CRM discovery establishes the migration scope.
