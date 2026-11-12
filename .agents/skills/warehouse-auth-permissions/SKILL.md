---
name: warehouse-auth-permissions
description: Identity, JWT, refresh tokens, roles, and the permission catalog of this app — how permission checks actually work at runtime, how to add a permission end-to-end (enum, policy name, Persian UI metadata, controller policy, seed, Vue route/menu/buttons), column-level field permissions, session sync in the browser, and 401/403 handling.
whenToUse: Any login/token/role/permission work, hiding or gating a feature, adding a new permission, or debugging unexpected 403s.
---

# Auth, roles & permissions

## Stack

ASP.NET Identity Core (`ApplicationUser : IdentityUser<Guid>` with `FullName`, `IsActive`, profile image) + EF stores + `SignInManager` + JWT Bearer. `DefaultRoles.Admin` and `DefaultRoles.User` are seeded by `IdentitySeeder` together with `IdentitySeed` users from `appsettings.json`.

## Token flow

- `POST /endpoint/auth/login` → `LoginResponse { userId, accessToken, accessTokenExpiresAtUtc, refreshToken, refreshTokenExpiresAtUtc, permissions[] }`. `permissions` is `AppPermission[]`, serialized as **strings**.
- `POST /endpoint/auth/refresh-token` rotates the refresh token. Refresh tokens are stored hashed (SHA-256, unique index) with security/concurrency stamps, `ReplacedByTokenHash`, revocation timestamps — rotation invalidates the old token (`RefreshToken` entity in `Infrastructure/Identity`).
- JWT claims (`JwtTokenGenerator`): `sub`, `jti`, `email`, `nameidentifier`, `name`, one `ClaimTypes.Role` per role, plus every role claim (`permission`) flattened and de-duplicated. Note `MapInboundClaims = false`, `NameClaimType = sub`, clock skew 30 s.
- Password policy: min 8, upper+lower+digit+non-alphanumeric; lockout 5 attempts / 15 min.
- Tokens are **not** refreshed automatically in the SPA; `expireSession()` clears storage and broadcasts on a `BroadcastChannel`, and the UI redirects to login.

## How authorization really resolves (important)

`PermissionAuthorizationHandler` **does not trust the token's permission claims**. It reads `sub`/`nameidentifier`, then `IUserAccessService.GetAccessAsync(userId)` which joins `UserRoles → RoleClaims` in the DB (per-request scoped cache) and checks `IsActive`. So:

- Removing a permission takes effect on the **next request**, without re-login.
- Deactivating a user immediately blocks all their calls.
- The SPA caches permissions in its session and re-syncs on each navigation via `GET /endpoint/auth/access` (`synchronizeSessionPermissions`) — a stale menu entry is possible only for a moment.

Policies are generated at startup: `AddPermissionAuthorization()` registers one policy per `PermissionPolicyNames.All`, each requiring an authenticated user + `PermissionRequirement`.

## The permission catalog

Three files, always edited together:

1. `Warehouse.Application/Common/Authorization/AppPermission.cs` — the enum (53 members). Enum **name is the policy name**.
2. `Warehouse.Application/Common/Authorization/PermissionPolicyNames.cs` — consts grouped in nested static classes (`UserManagement`, `RoleManagement`, `Auditing`, `MasterData`, `Inventory`) + `Groups` (`PermissionPolicyGroup { Key, DisplayName, Policies }` with Persian labels, ordered as shown in the role UI) + `All` + `IsDefined`.
3. `Warehouse.Server/Controllers/*` — `[Authorize(Policy = PermissionPolicyNames.X.Y)]`.

`Groups` is the single source for the role-permission screen. `PermissionPolicyNamesTests.Groups_ContainEveryPermissionExactlyOnce` **fails if the enum and `Groups` drift**, and other tests pin group keys/order (e.g. goods receipts vs goods issues are separate groups, invoices are their own group). Any new permission therefore needs: enum member → const → `Groups` entry with a Persian display name.

Because `IdentitySeeder` grants `PermissionPolicyNames.All` to `Admin`, adding to `Groups` also grants it to Admin on next seed run.

Current groups and their meaning: `department-deliveries` تحویل به واحد, `department-receipts` برگشت از واحد, `warehouse-stock` موجودی انبارها, `users`, `roles`, `auditing`, `goods-receipts` ورود کالا (incl. per-column read permissions and metric-read permissions), `goods-issues` خروج کالا, `invoices` فاکتورها, `master-data` داده‌های پایه.

Read/write are deliberately separate everywhere: e.g. `WarehouseStockView` never implies `WarehouseOpeningBalanceManage`. When you gate a write action, add a distinct permission instead of reusing a read one.

## Column-level (field-level) permissions

Goods-receipt columns can be individually hidden: `GoodsReceiptsWarehouseRead`, `GoodsReceiptsInvoiceStatusRead`, `GoodsReceiptsCounterpartyRead`, `GoodsReceiptsInvoiceNumberRead`, `GoodsReceiptsReceiptNumberRead`.

Mechanism — copy it for any future sensitive column:
1. `GoodsReceiptColumnAccess` record (`Application/Common/Models/Inventory/`) with `CanRead(field)`, `Apply(dto)` scrubbing fields, `All`.
2. `GoodsReceiptColumnAccessFilter` (`Server/Filters/`) as `[TypeFilter]` on the controller: resolves policies via `IAuthorizationService`, injects `ColumnAccess` into the query records (`with { ColumnAccess = access }`) so the query can avoid `SELECT`ing them, and scrubs the outgoing `Result<T>` payloads.
3. Client: `useGoodsReceiptColumnPermissions` + conditional `dt-columns` slots.

## Endpoints

| Method | Path | Notes |
|---|---|---|
| POST | `endpoint/auth/login` | anonymous |
| POST | `endpoint/auth/register` | anonymous; creates an **inactive** account with **no roles** (`IdentityService.CreateUserAsync` sets `IsActive=false`) — an admin must activate it and assign roles before first login |
| POST | `endpoint/auth/refresh-token` | anonymous, rotates |
| GET | `endpoint/auth/access` | `AppPermission[]` for the current user |
| GET/PUT | `endpoint/auth/profile` | own profile (+ `PUT profile/password`) |
| GET/POST/PUT/DELETE | `endpoint/admin/users…`, `endpoint/admin/roles…` | guarded by `UsersRead/Manage`, `UserRolesManage`, `RolesRead/Manage`, `RolePoliciesManage` |
| POST/PUT | `endpoint/admin/users/{id}/roles`, `endpoint/admin/roles/{name}/policies` | add or set (replace) |
| GET | `endpoint/admin/audit-logs` | `AuditLogsRead` |

`UserManagementController` and `RolePermissions.vue`/`Roles.vue`/`Users.vue` implement the admin UI; `GetRolePoliciesQuery` returns `RolePermissionGroupSummary` lists so the UI renders `Groups` with checkbox state.

## Frontend gating (three layers, all required)

1. **Route**: `meta: { requiresAuth: true, requiredPermission: 'WarehouseStockView' }` — the global guard in `src/router/index.ts` redirects to `/dashboard` when missing.
2. **Menu**: `DashboardLayout.vue` computes `can…` flags from `session.permissions` and `v-if`s links (also inside sidebar groups).
3. **Buttons/columns**: `const { has } = usePermissions()` → `has('DepartmentReceiptsCreate')`.

`src/services/auth.ts` owns storage (`localStorage` when "remember me", else `sessionStorage`), the cross-tab `BroadcastChannel('warehouse.auth-session')`, `clearSession`, `expireSession`, and `sessionExpiredMessage`.

## Failure handling contract

- Missing/expired token → service wrappers call `expireSession()` on **401**; the app routes to login preserving `?redirect=`.
- 403 → API returns the Persian "شما مجوز انجام این عملیات را ندارید." fallback; UI should not pretend the action succeeded.
- 409 concurrency → show the conflict message and refresh the row; do not retry blindly.
- Never add client-side-only permission checks as the sole protection — the API policy is authoritative.

## Checklist: adding a permission

1. `AppPermission` member named after the action (`GoodsIssuesReopen` style).
2. Const in the right `PermissionPolicyNames` nested class; entry in `Groups` with a Persian label.
3. Controller action `[Authorize(Policy = …)]`; add matching checks wherever a composite response needs it (see `CanManageInvoiceAsync`).
4. Router `meta.requiredPermission`, menu `v-if`, button `v-if`.
5. Run `dotnet test Warehouse.Application.Tests` (enum/groups parity) and add an HTTP test asserting 403 without the permission (pattern: `Server.Tests/Integration/WarehouseStockPermissionTests.cs`, `DepartmentDocumentPermissionTests.cs`).
