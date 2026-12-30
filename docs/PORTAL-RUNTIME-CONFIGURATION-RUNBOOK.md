# Portal API runtime configuration runbook

## Scope and separation

This runbook applies only to the dedicated Manager Portal API in this repository. It does not apply to the mobile WebService, mobile database, iOS/Android, AI Receptionist, or mobile Stripe flows.

The Portal billing adapter is restricted in code to the Hexagon DSD Stripe account. Do not provide the mobile Stripe key, the SERVICEAPP S.L. Stripe key, or any other Stripe account key.

No production resources, secrets, database grants, or deployments are created by this document.

## Required runtime configuration

Inject values at runtime through the dedicated Portal service's task/container secret and environment configuration. Never commit secret values to Git, appsettings, workflow YAML, issue comments, or logs.

| Setting | Accepted configuration key | Purpose |
|---|---|---|
| Cognito region | `Authentication:Cognito:Region` (defaults to `eu-west-2`) | Portal User Pool region |
| Cognito User Pool ID | `Authentication:Cognito:UserPoolId` | JWT issuer; must begin with the configured region plus underscore |
| Cognito app client ID | `Authentication:Cognito:AppClientId` | Exact access-token `client_id` allow-list |
| Dynamics CRM connection | `ConnectionStrings:MicrosoftDynamicsCRM`, `MicrosoftDynamicsCRM`, or `CRM_CONNECTION_STRING` | Dedicated Portal service's read-only Dataverse application connection |
| Portal PostgreSQL connection | `ConnectionStrings:PortalDatabase` or `PORTAL_DATABASE_CONNECTION_STRING` | Dedicated Portal-owned database; not the mobile database |
| Portal Stripe secret | `Stripe:SecretKey` or `STRIPE_SECRET_KEY` | Hexagon DSD Stripe account only |

### Dynamics CRM connection

Use a dedicated Dataverse application user/service principal and a least-privilege security role. The manager-membership and country-entitlement adapters currently perform read operations only. The runtime CRM identity must not be granted broad system-administrator rights or write privileges merely to make these reads work.

The Xrm Tooling client accepts an app-secret connection string in this general form; all placeholders must be replaced in the secret store, not in source:

```text
AuthType=ClientSecret;Url=https://<organisation>.crm.dynamics.com;ClientId=<application-client-id>;ClientSecret=<secret>
```

Confirm the actual Dataverse organisation URL, application registration, tenant consent, and role assignment with the CRM administrator. Do not reuse credentials from the mobile WebService or copy legacy SQL identity records into the Portal database.

The account membership query first reads live entity metadata and fails closed unless all ten configured manager/board attributes exist as Lookup attributes targeting Contact. This metadata check is not yet a production CRM validation.

### Portal PostgreSQL

The database must be a dedicated Portal database. Migration `006_cognito_crm_identity_links.sql` must be applied through the approved database change process before the membership resolver can find identity links.

The runtime role must receive only the permissions needed to read the identity-link table (SELECT). It must not be able to insert, update, delete, truncate, own the schema/table, or bypass row-level security. Identity-link creation and revocation remain an audited operator-only process described in `COGNITO-CRM-IDENTITY-LINK-OPERATOR-RUNBOOK.md`.

Do not point this connection at the legacy/mobile SQL database.

### Cognito

Use a dedicated Portal User Pool and app client, not an assumed mobile app client. The API accepts only cryptographically validated Cognito access tokens with `token_use=access`, non-empty `sub`, and exact configured `client_id`. It rejects ID tokens and refresh tokens.

Cognito authentication alone does not establish a Dynamics Contact identity. Each manager must have an independently verified operator-created mapping in `portal.cognito_crm_identity_links`. Never infer the mapping from email, phone, Cognito username, or browser-supplied Contact ID.

### Stripe

Provide only the secret key for the approved Hexagon DSD Portal Stripe account. At startup/read time, the catalog adapter checks the account identity against its configured expected account ID before reading prices. Do not create duplicate products or use mobile/AI Receptionist Stripe credentials.

## Readiness endpoint

`GET /health/ready` now returns HTTP 503 when any required integration configuration is missing or the Cognito User Pool ID does not match the configured region. Its response lists missing setting names only; it never returns secret values.

This is deliberately a configuration-readiness gate, not a live connectivity probe. CRM, PostgreSQL and Stripe connectivity are checked by their respective request paths. A successful readiness response does not prove that credentials are valid, that CRM metadata matches, that the identity-link migration is applied, or that operator identity links exist.

`GET /health/live` remains a process-liveness endpoint and does not depend on external services.

## Activation checklist

- [ ] Dedicated Portal Cognito User Pool and app client confirmed.
- [ ] Dedicated Portal PostgreSQL provisioned; migration 006 reviewed and applied.
- [ ] Portal API database role provisioned with SELECT-only identity-link access.
- [ ] Dedicated Dataverse application user and read-only security role approved.
- [ ] CRM connection supplied through the Portal service secret store.
- [ ] All ten manager lookup attributes verified against live CRM metadata.
- [ ] Operator identity proofing and dual-review process completed before creating any identity links.
- [ ] Hexagon DSD Portal Stripe secret injected; account identity check verified.
- [ ] Readiness returns 200 with configuration present; individual dependency smoke tests pass.
- [ ] Frontend authentication/session migration separately designed and tested. The currently active Premium Blue legacy-cookie shell is not authenticated by this Cognito API.
- [ ] Separate explicit approval obtained before any production deployment or traffic cutover.

Until these checks are completed, do not route production Portal traffic to this API.
