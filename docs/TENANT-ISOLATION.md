# Portal tenant isolation — implementation contract

## Scope

This design applies only to the new Website/Property Manager Portal backend and its dedicated PostgreSQL database. It must not be applied to the ServiceApp mobile database or mobile backend.

Dynamics CRM remains authoritative for communities, buildings, facilities, owners, residents and business relationships. SharePoint remains the existing file/document store. PostgreSQL stores only Portal-owned operational records such as booking transactions and technical processing state.

## Tenant resolution

Read [CRM identity and community-membership evidence](CRM-IDENTITY-AND-MEMBERSHIP-EVIDENCE.md) before implementing the membership resolver. The legacy manager mapping and resident/property relationships are different; neither Cognito `sub` nor an email address is a verified CRM Contact ID. Until a trusted server-controlled identity bridge is configured, the new API must fail closed.


The API must authenticate the caller and resolve their active community membership server-side using the verified identity and existing CRM relationship. A browser-supplied community ID, tenant ID, CRM GUID, URL parameter or request-body field is never sufficient proof of membership.

A user may belong to more than one community. The selected community must be checked against the caller's current memberships and role on every request; switching community context must not preserve authorization from the previous community.

## Database enforcement

The initial migration at database/postgresql/001_portal_operational_foundation.sql enables and forces PostgreSQL Row-Level Security on the first Portal-owned operational table.

The backend must open a database transaction, verify membership, set portal.tenant_id transaction-locally with set_config(..., true), execute all tenant queries in that same transaction, and commit or roll back. This prevents tenant context leaking through pooled connections.

The runtime DB role must be separate from the migration/table-owner role and must not have BYPASSRLS. It must not own protected tables. Grant only required privileges. Missing tenant context must fail closed.

RLS is defense in depth, not a substitute for application-level identity, membership and role authorization.

## Required security tests before production

- No tenant context: zero tenant rows visible; tenant inserts/updates denied.
- Tenant A cannot read, update or delete Tenant B records.
- Tenant A cannot create a record with Tenant B tenant ID.
- A user belonging to A and B can access only the community explicitly selected and revalidated for that request.
- A pooled DB connection does not retain the previous request's tenant context.
- CRM IDs in payloads cannot bypass membership checks.
- SharePoint metadata and file-content endpoints apply the same community/role authorization before returning content or links.
- Background jobs resolve tenant scope from trusted persisted operation records, never untrusted queue payloads alone.

## Concurrency and booking rules

Booking availability must be checked and reserved transactionally. The final implementation must prevent overlapping confirmed bookings for the same facility under concurrent requests, using a database-enforced constraint or appropriately locked/serializable transaction. A preflight availability read alone is insufficient.

## Deployment gate

This SQL is a source-controlled migration only. It has not been run against any database. Do not execute it until a dedicated Portal PostgreSQL database and least-privilege runtime/migration roles have been provisioned and verified. Never point it at izarzadcaprod2.