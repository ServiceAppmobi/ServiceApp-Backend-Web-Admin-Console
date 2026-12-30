# CRM identity and community-membership evidence

**Status: read-only legacy-source discovery completed; Cognito-to-CRM identity-link and CRM membership components are implemented and covered by tests, but production provisioning and live Dynamics metadata/connection validation remain outstanding.**

This note records evidence found in the existing legacy source repository `ServiceAppmobi/ServiceApp-Backend`. That repository was inspected read-only. No files, databases, services, or mobile API behavior in it were changed.

## Verified legacy identity mapping

The legacy application maps its authenticated ASP.NET Identity user ID to a Dynamics CRM Contact GUID through the `AspNetUserDetails` record:

- `Aspnetuserdetails.userid` maps to SQL column `UserId`.
- `Aspnetuserdetails.useridcrm` maps to `UserIdCrm`.
- The old API obtains the logged-in user details from its existing identity/session and then uses `useridcrm` as the Dynamics Contact ID.

This mapping is persisted in the legacy SQL-backed identity store. It is **not** a Dynamics CRM relationship, and it is not evidence that a Cognito `sub`, email address, or browser-provided Contact ID is the same identifier.

## Verified legacy manager/community relationship

The legacy `GetCommunitiesByUser` query returns Dynamics `account` records when the mapped Contact is associated with one of these account lookups:

- `new_contact_account_Kontaktpodstawowy`
- `new_contact_account_Iczlonekzarzadu`
- `new_contact_account_IIczlonekzarzdu`
- `new_contact_account_IIIczlonekzarzadu`
- `new_contact_account_IVczlonekzarzadu`
- `new_contact_account_Vczlonekzarzadu`
- `new_contact_account_VIczlonekzarzadu`
- `new_contact_account_VIIczlonekzarzadu`
- `new_contact_account_VIIIczlonekzarzadu`
- `new_contact_account_IXczlonekzarzadu`

The old `CommunityBelongsToUser` implementation is narrower: it checks the selected account's `new_Kontaktpodstawowy` lookup against the mapped Contact. It does not by itself validate every board-member lookup used by `GetCommunitiesByUser`. The new Portal must use one consistent, explicit role policy and must not silently reduce the set of valid memberships.

## Separate resident relationship — not sufficient for manager access

The legacy resident/community helper also checks:

- Contact `ParentCustomerId` when it references an `account`;
- `new_lokal.new_Najemca1`, `new_lokal.new_wasciciel`, or `new_lokal.new_wlasciciel2` and the apartment's `new_Wsplnota`.

A separate tenant classifier also checks owner/tenant lookups on `new_piwnica`, `new_lokal`, `new_garaz`, and `new_miejsceparkingowe`.

These are resident/property relationships. They must not be treated as proof of property-manager or board-member authorization.

## Role source in the legacy application

The old application determines administrator capability from its ASP.NET Identity role table (role ID `1`) and combines that with the resident/tenant classification. That role data is in the legacy identity store, not in the CRM account lookups listed above.

The new backend now has Cognito JWT bearer authentication middleware. It validates the configured User Pool issuer, JWT signature and lifetime, and accepts only access tokens whose `client_id` matches the configured Portal app client; Cognito ID tokens are rejected. Configuration keys are `Authentication:Cognito:Region`, `Authentication:Cognito:UserPoolId`, and `Authentication:Cognito:AppClientId`. If the User Pool or app client is missing or inconsistent with the region, JWT authentication fails closed. The API now registers `DynamicsCrmTenantMembershipResolver` as `ITenantMembershipResolver`. It resolves Cognito `sub` through the new Portal-owned `portal.cognito_crm_identity_links` table, then checks the selected Dynamics account against the ten verified manager/board lookup fields. The identity-link table is a mapping only; it does not copy CRM Contact or account data. A Cognito `sub` remains an authenticated identity, not a Dynamics Contact GUID. The mapping is not populated and the migration has not been applied, so the resolver currently fails closed for users without an operator-verified active link.

A read-only query component, `Security/DynamicsCrmManagerMembershipQuery.cs`, checks the selected Dynamics `account` against the primary-contact and nine board-member lookups. The attribute names are checked against live Dynamics account metadata before any membership query: every configured field must exist as a Lookup attribute targeting `contact`; a missing, renamed, or incorrectly typed field fails closed. This metadata guard has unit tests, but it has not yet been run against the production CRM environment. The query accepts only the CRM Contact GUID returned by the server-side identity-link resolver. `DynamicsCrmTenantMembershipResolver` composes those two checks and is registered in dependency injection. It does not expose a route or create/modify identity links.



## Cognito authentication implementation status

The dedicated API now configures ASP.NET Core JWT bearer validation against the configured Cognito User Pool issuer. `MapInboundClaims` is disabled so the standard Cognito claim names remain available. The API requires `token_use=access`, a non-empty `sub`, and an exact `client_id` match to the Portal app client after cryptographic JWT validation. It does not accept ID tokens or tokens issued to another app client. The authorization policy `PortalCognitoUser` is available for future business endpoints; every new business endpoint must explicitly require it.

This does not complete tenant authorization. No CRM Contact ID is inferred from `sub`, email, phone, or client input. There is also a frontend integration boundary to resolve: the currently mounted Premium Blue `LegacyPortalShell` calls the existing same-origin CRM endpoints with the legacy session cookie, while the separate Cognito-based `PortalGate` is not the active shell. The new backend's Cognito JWT middleware does not authenticate that legacy cookie. Do not point the current shell at this API or claim a unified login until a deliberate session migration or supported token exchange is designed and tested. The identity-link resolver and manager membership query are now wired together in the dedicated backend. Production activation remains blocked on provisioning the dedicated Portal database, the operator-verified identity links, the correct CRM connection secret, and a live metadata/authorization test. Existing read-only billing catalog/availability/quote routes remain anonymous because they do not expose tenant records or perform a payment; any future tenant-specific billing or checkout route must require authentication and per-account membership/role checks.


## Operator-verified identity-link foundation (not yet provisioned)

Migration `database/postgresql/006_cognito_crm_identity_links.sql` creates a Portal-owned mapping table containing only Cognito `sub`, Dynamics Contact GUID, verification/creation audit metadata, and revocation metadata. It has partial unique indexes enforcing at most one active Cognito subject per CRM Contact and one active CRM Contact per Cognito subject. Revoked rows remain as audit history. Public privileges are revoked. The Portal API runtime role must receive SELECT only after the dedicated database role is provisioned; it must not receive INSERT/UPDATE/DELETE. The migration has not been applied to any database.

`PostgresCrmContactIdentityLinkResolver` reads exactly one verified, non-revoked link. Missing links return no identity; duplicate rows or missing database configuration fail closed. No self-service linking endpoint exists. Links must be created by an approved operator workflow after identity proofing, and revoked by an operator-controlled process. Do not populate links by matching email, phone, Cognito username, or user-supplied Contact GUID.

`DynamicsCrmTenantMembershipResolver` checks the resolved Contact against the selected Dynamics account on each resolution. Blank subjects, empty account IDs, missing identity links, and negative CRM membership results deny access. It is registered as `ITenantMembershipResolver` and is ready for use through `TenantContextResolver` by tenant-specific business routes.

The API now also exposes `GET /api/v1/memberships`, protected by `PortalCognitoUser`. It reads the validated Cognito `sub`, resolves the operator-verified CRM Contact link server-side, and returns only the account IDs where that Contact is the primary contact or one of the nine board members. The CRM query is paginated and returns only `accountid`; it does not accept a user-supplied Contact ID or copy account data. Missing identity links return 403; missing database/CRM configuration returns 503. Each future tenant-specific read/write must still use `TenantContextResolver` to recheck membership for the requested account. The API also exposes `GET /api/v1/tenants/{tenantId}/context`, protected by the same Cognito policy. It treats the path ID only as a selector, calls `TenantContextResolver` and rechecks the signed-in manager's CRM membership for that exact account on every request; non-members receive 403. It returns only the tenant ID, active status, and source marker, not CRM contact data.

## Remaining identity cutover blocker

The active Premium Blue frontend still uses the legacy same-origin session cookie. The new API uses Cognito bearer tokens. There is no session exchange, Cognito frontend activation, production operator linking, production database migration execution, runtime database permission grant, or live CRM connection test. A controlled operator runbook is documented in `docs/COGNITO-CRM-IDENTITY-LINK-OPERATOR-RUNBOOK.md`. The legacy `AspNetUserDetails.UserIdCrm` lookup is evidence of how the old system mapped identities, not permission to connect the new Portal backend to the mobile/legacy identity database. Keep both paths separate until a separately reviewed cutover design is approved.

## Verified Dynamics manager lookup schema

The ten Account → Contact lookup attribute logical names are now cross-checked against the generated CRM model in the legacy repository, `ServiceAppmobi/ServiceApp-Backend`, file `RoyalApps/Models/crm.cs`. The corresponding legacy manager-account selection is `RoyalApps/Repositories/HomeRepository/HomeRepository.cs`, method `GetCommunitiesByUser`, which tests the same primary-contact and nine board-member relationships.

The attribute logical names are:

- `new_kontaktpodstawowy`
- `new_iczlonekzarzadu`
- `new_iiczonekzarzdu`
- `new_iiiczonekzarzdu`
- `new_ivczonekzarzdu`
- `new_vczonekzarzdu`
- `new_viczonekzarzdu`
- `new_viiczonekzarzdu`
- `new_viiiczonekzarzdu`
- `new_ixczonekzarzdu`

The generated model explicitly decorates the Account relationship properties with these `AttributeLogicalName` values and `RelationshipSchemaName` values. This distinction matters: the membership QueryExpression filters by the attribute logical names, not the relationship schema names. A regression test pins the complete ordered list, and a separate metadata contract test requires all ten live CRM attributes to be Lookup fields targeting Contact.

The account-directory paging loop has also been extracted into a deterministic helper and regression-tested for multiple pages, paging-cookie propagation, duplicate IDs, rows without `accountid`, and cancellation before a CRM call. The production implementation still requests only the `accountid` column and retains the ten-field OR membership filter.

This is source-code schema evidence, not proof that the current production Dynamics environment still has identical published metadata. The live metadata check remains mandatory and has not yet been run against production CRM.

## Required production activation gate

Before enabling CRM-backed Portal routes, provide and verify a server-controlled identity bridge that maps the authenticated principal to exactly one CRM Contact ID (or a trusted internal identity record linked to that Contact). It must not be user-editable and must not be inferred from email, phone, `sub`, query parameters, request bodies, or local storage.

Then implement a Dynamics membership resolver that:

1. Resolves the Contact only through that trusted identity bridge.
2. Queries the selected Dynamics `account` on every request.
3. Accepts the documented primary-contact and board-member relationships according to an approved role policy.
4. Separately checks resident/property relationships only for resident-facing permissions.
5. Returns no access when CRM, identity mapping, or membership data is unavailable.
6. Revalidates after every account switch; never reuses authorization from a previously selected account.

Do not connect this new backend to the mobile database or copy legacy identity rows into a shadow Portal database. Do not modify the existing mobile backend or its authentication flow as part of this work.

## Source evidence

Read-only source files inspected in `ServiceAppmobi/ServiceApp-Backend`:

- `RoyalApps/Repositories/HomeRepository/HomeRepository.cs`: `GetCommunitiesByUser`, `CommunityBelongsToUser`, `IsUserAdmin`, `GetUserRoles`, `CheckIfUserIsTenant`.
- `RoyalApps/Areas/api/Repositories/CommunityRepository/CommunityApiRepository.cs`: `GetUserCommunityAccount` and `CheckIfCommunityMember`.
- `RoyalApps/Areas/api/Repositories/HomeRepository/HomeApiRepository.cs`: `LoggedUserDetails`.
- `RoyalApps.Data/ModelMaps/AspNetUserDetails.cs` and `RoyalApps.Data.SqlServer/Mapping/AspNetUserDetailsMap.cs`: legacy `UserId` to `UserIdCrm` mapping.
- `RoyalApps/Areas/api/Controllers/ApiControllerBase.cs`: legacy administrator/resident role decision.

This is source-code evidence, not a live CRM query or a production authorization test.
