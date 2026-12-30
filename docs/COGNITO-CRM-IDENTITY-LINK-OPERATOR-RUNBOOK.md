# Cognito ↔ Dynamics CRM identity-link operator runbook

## Purpose and safety boundary

This is a manual, privileged provisioning procedure for the dedicated Portal database. It is not a self-service flow and must not be exposed as an API endpoint. The API runtime database role is read-only for `portal.cognito_crm_identity_links`; it must never receive INSERT, UPDATE, DELETE, TRUNCATE, schema-owner, or migration privileges.

The link joins a Cognito access-token `sub` to an existing Dynamics CRM Contact GUID. It does not create, copy, or update CRM records. Never infer the Contact from email, phone, Cognito username, display name, or a browser-supplied GUID.

## Required preconditions

1. Confirm the request is for the dedicated Manager Portal, not the mobile app or AI Receptionist.
2. Authenticate the requester using the organisation's approved identity-proofing procedure. The proofing operator must not rely solely on an email address, phone number, or information supplied in the browser.
3. Independently locate the person's existing Contact record in the authoritative Dynamics CRM environment. Confirm the Contact GUID from CRM itself.
4. Confirm the Contact is currently listed in at least one target community Account as `new_kontaktpodstawowy` or one of the nine board-member lookup attributes documented in `CRM-IDENTITY-AND-MEMBERSHIP-EVIDENCE.md`. A resident, tenant, owner, or property relationship is not sufficient.
5. Obtain the Cognito `sub` from a trusted administrator-side Cognito lookup for the exact Portal User Pool. Do not accept a `sub` supplied by the requester. Do not use an ID token as proof of Portal API access; the API accepts Cognito access tokens.
6. Have a second authorised operator review the CRM Contact GUID, Cognito subject, target account membership, request/ticket, and proofing outcome.
7. Record the change ticket in the database connection's `application_name` for audit traceability. Do not put personal data in the application name.

If any precondition cannot be met, do not create a link. Escalate for manual investigation.

## Database role requirements

- Run the migration using the controlled schema-migration identity.
- The API runtime role receives SELECT only on this table after the migration and must not own the schema/table.
- Use a separate named operator provisioning database role for link creation/revocation. It must not be used by the running API.
- Keep the operator credential out of source control, application settings, logs, and this repository.
- Apply the SQL below in a transaction using the operator database role. The table's unique indexes reject duplicate active subject or Contact links.

## Create an identity link

Replace the three placeholder values only after the preconditions above have been independently completed. Use the exact Cognito subject from the trusted User Pool lookup and exact Contact GUID from Dynamics CRM.

```sql
BEGIN;
SET LOCAL application_name = 'portal-identity-link:<change-ticket>';

INSERT INTO portal.cognito_crm_identity_links
    (id, cognito_sub, crm_contact_id, verified_at, created_by)
VALUES
    (gen_random_uuid(),
     '<verified-cognito-sub>',
     '<verified-dynamics-contact-guid>'::uuid,
     now(),
     current_user || ':' || current_setting('application_name'));

-- Verify only the newly created active relationship before committing.
SELECT id, cognito_sub, crm_contact_id, verified_at, created_at, created_by
FROM portal.cognito_crm_identity_links
WHERE cognito_sub = '<verified-cognito-sub>'
  AND revoked_at IS NULL;

COMMIT;
```

If the INSERT fails, do not work around the unique constraint by changing an existing link. Investigate whether a prior active link exists and use the revocation process only after independent review.

## Revoke an identity link

Revoke the exact active link by its row ID. Do not delete the row; revocation history is retained.

```sql
BEGIN;
SET LOCAL application_name = 'portal-identity-revoke:<change-ticket>';

UPDATE portal.cognito_crm_identity_links
SET revoked_at = now(),
    revoked_by = current_user || ':' || current_setting('application_name')
WHERE id = '<identity-link-row-guid>'::uuid
  AND revoked_at IS NULL;

-- Confirm exactly one row was updated and inspect the resulting audit state.
SELECT id, cognito_sub, crm_contact_id, verified_at, created_by, revoked_at, revoked_by
FROM portal.cognito_crm_identity_links
WHERE id = '<identity-link-row-guid>'::uuid;

COMMIT;
```

If the UPDATE affects zero or more than one row, roll back and investigate. Revoke promptly when access is no longer authorised, the account is compromised, or the identity mapping is found to be incorrect.

## Post-provisioning verification

1. Confirm the API runtime role can SELECT the link but cannot INSERT, UPDATE, DELETE, TRUNCATE, or alter the table.
2. Call `GET /api/v1/memberships` with a valid Cognito access token for the exact Portal app client.
3. Confirm only Account IDs where the CRM Contact is a primary contact or one of the nine board members are returned.
4. Confirm a different Cognito subject, an unlinked subject, and a revoked subject receive no membership data.
5. Confirm the returned account list is not treated as a permanent entitlement cache. Tenant-specific endpoints must recheck membership through `TenantContextResolver` on each request.
6. Record the test outcome and ticket reference without recording access tokens, passwords, proofing documents, or unnecessary personal data.

## Important current limitation

This runbook is a controlled procedure, not an automated workflow. The migration has not been applied to a database, no operator role or API runtime grant has been provisioned, and no identity links have been populated. Do not attempt production linking until the dedicated Portal database and Cognito User Pool/app client are formally provisioned and the security review is complete.
