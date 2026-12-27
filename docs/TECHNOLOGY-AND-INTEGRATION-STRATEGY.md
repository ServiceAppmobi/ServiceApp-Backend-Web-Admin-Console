# Technology and integration strategy — Website and Property Manager Portal

**Status: approved architectural direction.** This document supersedes the former Dynamics CRM exit proposal. It does not authorize production changes or assume that external integrations have already been technically verified.

## 1. Purpose and scope

Build the backend for:
- the public website `serviceapp.mobi`;
- the Property Manager Portal at `serviceapp.mobi/portal/`.

The existing ServiceApp mobile application backend, mobile databases, mobile clients, mobile payments, and AI Receptionist are explicitly outside this project.

## 2. Established systems of record

The existing Microsoft architecture is retained. The Portal backend is an integration and application layer; it must not replace functioning CRM/document-management systems.

| Domain | System of record / owner | Rule |
|---|---|---|
| Communities, buildings, units, owners, residents, business contacts and CRM relationships | Microsoft Dynamics 365 CRM / Dataverse | Continue using the existing CRM model and records. Do not migrate or duplicate these domains into PostgreSQL without a separately approved, evidence-based reason. |
| Community documents, photos, attachments and files | Existing SharePoint integration connected to Dynamics CRM | Keep the current CRM–SharePoint relationship, libraries, metadata and document locations. Do not introduce S3 or another document repository for these files. |
| Email and mailbox workflows | Existing Microsoft Exchange | Reuse the existing Exchange environment for approved Portal email workflows. |
| Portal-specific operational transactions | New Portal backend and PostgreSQL, where appropriate | Store only data that genuinely belongs to Portal operations and is not already owned by Dynamics. |
| Portal application logic and API | Dedicated ASP.NET Core .NET 10 backend | Enforce authentication, tenant membership, authorization, validation, audit and integration orchestration. |

## 3. Dynamics CRM and SharePoint integration principles

1. Dynamics remains the authoritative source for CRM/business entities and their relationships.
2. SharePoint remains the authoritative document/file store. The existing Dynamics-to-SharePoint integration remains in place.
3. The Portal must reference existing CRM records and SharePoint document references; it must not create parallel community/person/document repositories.
4. Every Portal document operation must be authorized server-side against the authenticated user, their community membership, role, and the relevant CRM relationship before the backend returns document metadata or streams/downloads content.
5. Do not expose raw SharePoint access tokens, unrestricted library URLs, or public links as an authorization mechanism.
6. Preserve current SharePoint permissions and CRM associations. Any additional Portal authorization must be at least as restrictive; do not silently broaden existing access.
7. Integrations must use supported Microsoft APIs and the tenant's actual licensed configuration. No assumption is made about unverified API permissions, app registrations, SKU entitlements, or tenant settings.
8. Avoid unnecessary synchronization and shadow copies. If a read model/cache is later proven necessary, define its owner, fields, freshness, retention, and deletion behavior; it is not a second system of record.

## 4. PostgreSQL boundary

PostgreSQL is an additional operational database, not a replacement CRM. Candidate data includes:
- booking and facility reservation transactions, availability locks and concurrency control;
- Portal-specific workflow state not already represented in Dynamics;
- notification dispatch/outbox and idempotency records;
- technical audit events and integration processing state;
- narrowly scoped Portal preferences/configuration.

Before adding any table, document why the data does not belong in the existing Dynamics model. Do not copy entire CRM entities or SharePoint file content into PostgreSQL. PostgreSQL's engine has no per-core database license fee, but AWS compute, storage, backup, network and operations still incur costs.

## 5. Tenant isolation and authorization

- Resolve the tenant/community from authenticated server-side identity and verified CRM membership. Never trust a community name or tenant ID supplied by the browser.
- Every tenant-owned operational row must carry a tenant identifier and use tenant-scoped foreign keys and uniqueness constraints.
- Apply PostgreSQL Row-Level Security (RLS) as defense in depth where PostgreSQL stores tenant-owned records. The runtime role must not own tables or have BYPASSRLS; use FORCE ROW LEVEL SECURITY and a separate migration/owner role.
- Every business API, document operation, export, notification and background job must enforce tenant and role authorization.
- Add negative integration tests proving that a user from Community A cannot read, change, enumerate, export or download Community B data.
- Keep CRM identifiers as restricted integration references, never as bearer credentials or authorization tokens.

## 6. Identity and Microsoft integrations

Do not select or deploy a new identity provider by assumption. First inspect the existing authentication approach and available Microsoft identity/licensing configuration. Use the existing approved identity service if it meets the requirements.

Use least-privilege app registrations and supported Microsoft APIs for Dynamics/Dataverse, SharePoint and Exchange. Keep secrets in the approved AWS secret store; never commit credentials or tokens. Record API permissions and consent requirements before enabling each integration.

## 7. Payments and legal-entity boundary

All Portal commercial transactions belong exclusively to Hexagon Digital Services Delivery Ltd (Hexagon DSD) and its Stripe account. Do not create or use Portal products, prices, subscriptions, payment intents or webhooks under SERVICEAPP S.L. No Stripe writes until the Hexagon DSD account is connected and verified.

## 8. Hosting and deployment boundary

- ASP.NET Core .NET 10; AWS region eu-west-2.
- A dedicated Portal API service, runtime identity, secrets, logs, alarms and deployment pipeline must be used.
- Do not attach this backend to the mobile ECS service or mobile database `izarzadcaprod2`.
- Do not modify production CloudFront, DNS, Lightsail, mobile ECS, or production data without a reviewed cutover plan and explicit approval.
- No production deployment is authorized by this architecture document.

## 9. Delivery sequence

1. Preserve and document the existing Dynamics–SharePoint design; obtain a sanitized CRM/Dataverse metadata export or read-only metadata access before implementing entity-specific adapters.
2. Inspect existing authentication, tenant membership, CRM relationships, SharePoint document references and Exchange configuration.
3. Define the Portal API contracts against the recovered frontend contract.
4. Implement tenant/role authorization and cross-tenant negative tests before business CRUD.
5. Implement only the Portal-owned operational schema and migrations.
6. Add Dynamics, SharePoint and Exchange adapters using verified schemas and least-privilege permissions.
7. Implement Portal modules incrementally: cases, announcements, proposals/votes, bookings/facilities, messages and video-conference records, preserving the existing UI contract where appropriate.
8. Verify billing and notification flows against the approved Hexagon DSD account and actual provider configuration.
9. Run integration, security, restore and operational tests; only then prepare a separately approved deployment/cutover plan.

## 10. Explicit non-goals

- Replacing Dynamics CRM.
- Migrating the existing SharePoint document repository.
- Introducing S3 as a second community document store.
- Replacing Exchange.
- Copying all CRM data into PostgreSQL.
- Using Oracle or introducing an expensive commercial database engine.
- Modifying the mobile ServiceApp backend, mobile apps, mobile database or mobile Stripe flows.
- Production deployment or routing changes without approval.
