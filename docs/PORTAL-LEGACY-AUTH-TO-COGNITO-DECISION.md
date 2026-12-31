# Portal authentication integration decision

Status: implementation gate; no production authentication change has been made.

## Verified legacy authentication contract

The legacy ASP.NET application configures OWIN cookie authentication with:

- authentication type: `DefaultAuthenticationTypes.ApplicationCookie`;
- login path: `/pl/Account/Login`;
- an additional external sign-in cookie;
- OAuth bearer tokens through the legacy `/Token` endpoint.

The legacy `SessionHelper.GetSessionContainer` obtains the authenticated user's Identity `GetUserId()`, loads `LoggedUserDetails(loggedUserId)`, and uses the resulting `useridcrm` CRM Contact GUID to populate the legacy session container. The container itself is stored in ASP.NET server session state under `SessionContainer`.

The inspected source does **not** establish a supported cross-application cookie-validation contract for the new .NET 10 Portal API. It does not establish shared OWIN/Data Protection keys, cookie name/domain/path/samesite settings, session-store sharing, or a supported API that exchanges a legacy authenticated session for a trusted identity assertion. The browser's `sessionStorage.serviceapp_auth` flag is only a client-side navigation gate and is not authentication evidence.

## Decision

Do not forward the legacy cookie to the new API and do not accept a browser-supplied user ID, CRM Contact GUID, tenant ID, email, or phone as proof of identity.

Keep the new Portal API's Cognito access-token validation as the only supported authentication mechanism for the new API. The Cognito token must be a signed, unexpired access token for the configured Portal User Pool and app client. The API then resolves the Cognito `sub` through the operator-verified `portal.cognito_crm_identity_links` mapping and checks the user's current manager/board membership against Dynamics CRM on each tenant-scoped request.

The existing legacy Portal session may continue to authenticate the old Portal while migration is in progress, but it does not automatically authenticate requests to the new API.

## Required frontend migration

Before the Premium Blue Portal can call tenant-scoped reservation endpoints:

1. Provide a real Cognito sign-in flow for the new Portal frontend using the configured Portal User Pool/app client (configuration is not yet present in the repository runtime).
2. Store/refresh tokens using the selected Cognito-supported browser flow; send only the access token as `Authorization: Bearer`.
3. On sign-in, show only memberships returned by `GET /api/v1/memberships`; do not derive tenant access from local storage or a client-selected account ID.
4. Require the selected tenant to pass `GET /api/v1/tenants/{tenantId}/context` before loading tenant data.
5. Handle 401 as re-authentication required, 403 as no active verified membership, and 503 as an upstream identity/CRM/database integration outage. Never downgrade these failures to a local/demo session.

## Identity-link provisioning gate

The operator-runbook process remains mandatory: independently verify the person's identity, identify the exact CRM Contact GUID, confirm that contact is currently a primary contact or one of the configured board-member lookups on the CRM Account, obtain the Cognito `sub` from a trusted administrator-side Cognito lookup, and have a second operator review the mapping before inserting it using a privileged database role. Runtime API credentials remain SELECT-only.

No email/phone matching, automatic account linking, self-service linking endpoint, or mobile-backend identity modification is authorized by this decision.

## Validation still required

- Confirm the actual Portal Cognito User Pool and app-client IDs in the deployment configuration.
- Run a real Cognito sign-in and verify access-token claims against the configured app client.
- Verify the live Dynamics CRM lookup metadata and membership queries.
- Apply the Portal identity-link and reservation migrations only after separately approved production change planning.
- Provision and audit the first identity link through the documented privileged process.
- Complete browser/API end-to-end tests for login, logout, token expiry/refresh, no-link 403, CRM outage 503, and cross-tenant denial.

Until these checks pass, the new Portal API is an unconfigured integration foundation and must not be presented as production-ready.
