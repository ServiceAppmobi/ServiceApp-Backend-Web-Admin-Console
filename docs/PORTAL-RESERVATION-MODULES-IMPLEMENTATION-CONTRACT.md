# Portal facility and reservation domain — implementation contract

**Status:** engineering contract for implementation on the dedicated Portal backend branch. Not a production migration or deployment.
**Scope:** preserve the existing Pool/Gym workflows and add eight user-mandated reservation modules: EV Charger, Guest Parking, Spa & Sauna, Courts & Fields, Community Hall, Grill & Garden, Coworking, Work Room.

## 1. Non-negotiable module inventory

| Module key | Display name | Resource unit | Specific constraints to enforce server-side |
|---|---|---|---|
| `pool` | Pool | Pool / pool slot | Pool hours, capacity, safety rules, closures, existing operating procedures |
| `gym` | Gym | Gym / gym slot | Gym hours, capacity, equipment/maintenance closures, existing operating procedures |
| `ev_charger` | EV Charger | Charger connector / charging point | Connector-level exclusivity, configurable session duration and charging-point state |
| `guest_parking` | Guest Parking | Parking space | Space exclusivity, arrival/departure window, maximum stay and guest eligibility |
| `spa_sauna` | Spa & Sauna | Room / slot | Slot duration, capacity, cleaning/turnover buffer and operating hours |
| `courts_fields` | Courts & Fields | Court / field | Sport/resource type, slot duration, maintenance blocks and capacity |
| `community_hall` | Community Hall | Hall / room | Capacity, event policy, setup/cleanup buffers and approval |
| `grill_garden` | Grill & Garden | Area / grill | Capacity, operating hours, cleanup buffer, closures and usage rules |
| `coworking` | Coworking | Desk / room / seat | Seat/room capacity, booking duration, eligibility and opening hours |
| `work_room` | Work Room | Meeting/work room | Room capacity, equipment requirements, booking duration and buffers |

These are separate product modules and calendar experiences. A shared implementation engine is permitted, but no module may be reduced to an indistinguishable generic booking form. Pool and Gym remain first-class existing modules.

## 2. Data ownership and integration boundaries

- Dynamics CRM remains authoritative for communities/accounts, buildings, units, residents, contacts, membership and role relationships.
- The Portal operational store may own resource inventory, module-specific reservation policy, availability blocks, reservation state and audit events only after the CRM-to-Portal ownership boundary is approved.
- A CRM identifier stored as a reference is not authorization. Resolve authenticated Cognito subject to a verified CRM Contact, then verify the Contact's active manager/board membership in Dynamics for every tenant-scoped operation.
- Never accept a browser-supplied tenant ID, community ID, resource ID or actor identity as proof of access.
- Do not copy CRM-owned entities into a shadow PostgreSQL store. Do not silently migrate the existing Pool/Gym CRM booking contract into PostgreSQL; preserve it until its complete server-side contract and cutover plan are verified.
- No mobile backend, mobile database, mobile Stripe, iOS/Android, public website, DNS, CloudFront or existing production infrastructure changes are part of this work.

## 3. Shared operational model

The first implementation should use a shared domain model with explicit module-specific configuration, not eight unrelated persistence implementations. At minimum the domain needs:

1. **Module configuration** — tenant/community, module key, enabled state, display settings, timezone, policy version and permissions.
2. **Resource** — stable ID, module key, community scope, name/description, capacity, operational status, attributes/equipment and lifecycle timestamps.
3. **Reservation policy** — opening hours by local weekday, slot/session duration, buffers, booking horizon, lead time, cancellation deadline, max active reservations per member, approval requirement and module-specific settings.
4. **Availability block** — maintenance/closure/exception range with reason, actor and audit history.
5. **Reservation** — resource/module/community, start/end, requested by verified CRM contact, state, party/vehicle/session details only as required, decision actor/time/reason and idempotency key.
6. **Audit event** — append-only actor, action, previous/new state, timestamp, reason and correlation ID.

All timestamps are stored as `timestamptz` in UTC. Policy evaluation uses the community's configured IANA timezone. Reject invalid or ambiguous local-time inputs unless the API contract resolves the offset explicitly.

## 4. Reservation lifecycle

Allowed transitions must be explicit and tested:

- `requested` → `confirmed` or `rejected` by an authorized approver, or → `cancelled` by an authorized actor under policy.
- `confirmed` → `cancelled` or `completed` under policy.
- `rejected`, `cancelled` and `completed` are terminal unless a separately audited correction workflow is introduced.
- Modules configured for auto-confirm may create a `confirmed` reservation directly, but only after the same availability/capacity checks.
- Every state change records the acting authenticated subject, resolved CRM Contact, time, reason and correlation ID. Never trust a client-supplied actor.

## 5. Concurrency and availability correctness

Availability checks must be enforced inside a database transaction. A UI pre-check is advisory only.

- For exclusive resources (EV connector, parking space, single court/room where capacity is one), use a database constraint or transaction-safe locking strategy to prevent overlapping active reservations.
- For capacity-based resources (spa, hall, garden, coworking), calculate concurrent occupancy for the requested interval transactionally and reject requests exceeding capacity.
- Include configured setup/cleanup/turnover buffers in conflict detection.
- Availability blocks and maintenance closures participate in the same conflict calculation.
- Concurrent create/approve requests must not overbook. Add integration tests that race two requests for the last available capacity.
- Idempotency keys are tenant-scoped and persisted; retries return the original result rather than creating duplicate reservations.
- Cancelled/rejected reservations no longer consume capacity; completed reservations remain in history.
- Use half-open intervals `[start, end)` consistently so adjacent bookings can meet exactly at an end boundary when no buffer applies.

## 6. API surface to implement

The following is a target contract, not a claim that routes already exist:

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/v1/tenants/{tenantId}/reservation-modules` | List enabled modules visible to verified tenant member |
| GET | `/api/v1/tenants/{tenantId}/reservation-modules/{moduleKey}/resources` | List module resources |
| POST | `/api/v1/tenants/{tenantId}/reservation-modules/{moduleKey}/resources` | Create resource (manager permission) |
| PATCH | `/api/v1/tenants/{tenantId}/reservation-modules/{moduleKey}/resources/{resourceId}` | Update resource (manager permission) |
| GET | `/api/v1/tenants/{tenantId}/reservation-modules/{moduleKey}/availability` | Calendar availability for a bounded date range |
| POST | `/api/v1/tenants/{tenantId}/reservation-modules/{moduleKey}/availability-blocks` | Create closure/maintenance block |
| GET | `/api/v1/tenants/{tenantId}/reservations` | List reservations with module/resource/date/state filters |
| POST | `/api/v1/tenants/{tenantId}/reservations` | Create a reservation request |
| POST | `/api/v1/tenants/{tenantId}/reservations/{reservationId}/approve` | Approve (permission checked) |
| POST | `/api/v1/tenants/{tenantId}/reservations/{reservationId}/reject` | Reject with reason |
| POST | `/api/v1/tenants/{tenantId}/reservations/{reservationId}/cancel` | Cancel under policy |
| POST | `/api/v1/tenants/{tenantId}/reservations/{reservationId}/complete` | Complete an attended/finished reservation |

Every route requires Cognito access-token authentication and server-resolved CRM identity. Every tenant route revalidates current CRM membership. Every write also checks the relevant module permission and community assignment. Use request/response DTOs; never expose database entities directly. Pagination and bounded date ranges are mandatory for list/calendar APIs.

## 7. Authorization matrix (minimum)

| Action | Resident/member | Community manager / board member | Portal platform operator |
|---|---:|---:|---:|
| View enabled module/resources/availability | Yes, for own community | Yes | Support access only under audited operator policy |
| Create own reservation | Yes, subject to module eligibility | Yes | No implicit end-user booking |
| View all community reservations | No; own/authorized scope only | Yes | Audited support scope only |
| Approve/reject reservations | No | If configured and permission granted | No implicit approval |
| Configure resources/policies/closures | No | If permission granted | Platform configuration only, not tenant policy by default |
| Cancel reservation | Own reservation subject to policy | Authorized manager | No implicit tenant action |

The CRM board/manager relationship alone must not automatically imply every granular permission. Resolve the product role/permission model before enabling writes; fail closed where permission is missing or unknown.

## 8. Required automated tests

- Each of the ten module keys is recognized and independently configurable.
- Unknown module keys, disabled modules, cross-community resources and cross-tenant IDs fail closed.
- Member vs manager permission checks for every write.
- Every lifecycle transition valid/invalid path.
- Module-specific policy checks: charger connector, parking maximum stay, spa capacity/turnover, court slot duration, hall capacity/buffers, grill/garden cleanup, coworking seats, work-room equipment/buffers, Pool/Gym legacy rules.
- Opening hours, daylight-saving transitions, timezone conversion, booking horizon and cancellation deadline.
- Availability blocks and maintenance windows.
- Concurrent booking and approval race tests; no overbooking.
- Idempotent retries and audit completeness.
- Tenant RLS isolation with absent/empty/wrong tenant context.
- CRM membership revoked between requests is denied on the next request.
- No endpoint leaks another tenant's resource names, availability or reservation metadata.

## 9. Migration and release safety

- Add schema migrations only to the dedicated Portal PostgreSQL database and keep them unapplied until infrastructure approval.
- Keep the runtime DB role non-owner, without BYPASSRLS, and grant only required privileges. Tenant context is set transaction-locally only after server-side membership verification.
- Existing production Pool/Gym behavior must have a documented parity and cutover test before any data migration or route switch.
- Do not merge or deploy this work without separate explicit approval.
- No production DB migration, role grant, secret/configuration change, CRM write, Stripe write, or AWS change is authorized by this document.

## 11. Implementation progress (branch-only, 2026-12-30)

The following foundation has now been added to this branch:

- `ReservationModuleCatalog` defines ten separate module keys: Pool, Gym and all eight additional modules. Unknown or malformed keys fail closed.
- The module definitions retain module-specific constraints and distinguish exclusive resources from capacity-based resources and modules with turnover buffers.
- `ReservationPolicyRules` validates resource-level policy (timezone, weekday operating-hours JSON, slot/max duration, booking horizon, lead/cancellation values, capacity and turnover-buffer compatibility) and a separate `ReservationModulePolicy` for module-level settings. Module-level updates no longer require invented slot/capacity/turnover values. Both validators reject invalid time zones, malformed/overlapping schedules and invalid limits. No default operating hours, prices or booking durations are invented.
- `PortalReservationStore` now has PostgreSQL-backed methods for module settings, resources, reservations, availability blocks and audit events. Each method opens a transaction and sets the verified tenant context locally for forced RLS.
- `ReservationEndpoints` now exposes authenticated manager-only routes for module listing, resource listing/creation/update, module settings enablement/policy, calendar availability (resources, reservations and blocks), reservation creation and approve/reject/cancel/complete actions.
- Reservation creation uses a serializable transaction and locks the resource row before capacity checks. It checks active module/resource, operating hours in the community timezone, slot length, booking horizon, lead time, party size, availability blocks, turnover buffers and concurrent occupancy. Pending requests consume capacity so approval cannot overbook.
- Lifecycle rules are explicit and tested. Cancellation deadline and completion timing are enforced. Resource deactivation/capacity changes are blocked while active future reservations exist.
- Unit tests cover the complete ten-module register, all eight additional module definitions, unknown keys, exclusive capacity, unsupported turnover buffers, invalid resource and module-level operating hours/policy values and lifecycle transitions.
- `database/postgresql/007_reservation_modules_foundation.sql` defines tenant-scoped module settings, resources, resource policies, availability blocks, reservations and audit events. It uses forced RLS and tenant-local context. Foreign keys constrain resource/module/community references.

**Still not implemented or verified:** resident/member booking access (current CRM identity resolver only proves manager/board membership), finer-grained per-module permission roles, resource deletion/archive policy, notification integration, live CRM/Cognito/Portal-DB end-to-end tests and an authenticated session exchange between the existing production Portal and the new Cognito API. A first manager reservation workspace has been added in the separate Property-Manager frontend branch, including module catalogue, resource create/edit/activation, module policy editing, availability blocks, calendar reads, pending rescheduling and reservation lifecycle actions; it is not the active application entrypoint and has not been tested against a live API. The current route maps the verified Dynamics account ID as the community ID; multi-community tenants need an explicit CRM relationship resolver before enabling that case. The SQL migration is committed but has not been applied to any database. Latest backend build/test passed run 52864403179 on commit 7ffbb7d7699772074eb903215032c0b111b8cf57; latest frontend build passed run 52864351506 on commit ed2ca66e00a8cfe031843e9733a35247ee026e45. Do not treat this as a finished or production-ready reservation system.

## 10. Definition of complete

This work is not complete when the modules merely appear in navigation. Completion requires each module to have its own Premium Blue UI/calendar, real backend CRUD and lifecycle operations, persisted policy/resources/reservations, verified tenant/community authorization, module-specific validation, audit history, automated tests, and an end-to-end integration test against approved non-production CRM/Cognito/Portal database resources. The full existing production Portal module inventory must also reach functional parity; this reservation contract does not replace that wider requirement.
