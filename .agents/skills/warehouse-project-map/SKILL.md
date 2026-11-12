---
name: warehouse-project-map
description: Entry point for the Warehouse (انبارداری) repo. Lists every layer, the verified build/run/test/migration commands, config keys, generated-vs-source directories, the largest files to avoid reading blindly, and routes to the deeper skill for each area. Load this before any repo-wide exploration.
whenToUse: Any task in this workspace. Orient here first, then load only the one or two topical skills the task needs.
---

# Warehouse — project map

Persian (RTL) warehouse management system. ASP.NET Core API + Vue 3 SPA in one repo. All UI copy, error messages and validation messages are **Persian in source** (no i18n framework).

Implemented domains: goods receipt (ورود کالا), goods issue (خروج کالا), invoices (فاکتور), department delivery (تحویل به واحد), department receipt (برگشت از واحد), warehouse stock (موجودی انبارها), master data, identity/roles/permissions, audit log.

## Skills in this set

| Skill | Use when |
|---|---|
| `warehouse-backend-feature-slice` | adding/changing any Application or Server feature |
| `warehouse-inventory-domain-rules` | touching stock, documents, invoices, finalization, linking |
| `warehouse-auth-permissions` | login, JWT, roles, permissions, 401/403, column-level access |
| `warehouse-frontend-vue-patterns` | any `.vue`/`src/services`/composable work |
| `mophy-ui-design-system` | styling, layout, theme, tables, modals (موفی template) |
| `warehouse-testing-strategy` | writing or running tests |
| `warehouse-excel-pdf-printing` | print/PDF/Excel import-export via LibreOffice |

## Way of working (developer preference)

- Write the complete code changes first; run the build/type-check once at the end, not in the middle of the work.
- Skip non-essential verification steps and deliver the result as fast as possible.

## Stack (verified versions)

- .NET **net10.0**; EF Core 10 + SQL Server; MediatR 14 (CQRS) + FluentValidation 12 + AutoMapper 16; ASP.NET Identity + JWT Bearer; Serilog; Swashbuckle.
- Vue **3.5** + TypeScript 6 + Vite 8; `datatables.net-vue3` (Bootstrap 4 build); vee-validate + zod; sweetalert2; `vue3-persian-datetime-picker`; `@persian-tools/persian-tools`.
- Tests: xUnit 2.9.3, NSubstitute, `Microsoft.AspNetCore.Mvc.Testing`, coverlet.

## Solution layout (`Warehouse.slnx`)

```
Warehouse.Domain/          entities, enums, StockQuantityPolicy (no dependencies)
Warehouse.Application/     MediatR features, interfaces, Result, filters, validation
Warehouse.Infrastructure/  EF DbContext + migrations, Identity, repositories, PDF services
Warehouse.Server/          controllers (endpoint/*), Contracts, authorization, exception handlers
Warehouse.client/          Vue SPA (src/)
Warehouse.*.Tests/        4 test projects (see warehouse-testing-strategy)
docs/                      stock-management + excel->pdf design notes — read before those areas
92143_mophy (1)/xhtml/     Mophy template source (reference only)
Warehouse.client/public/mophy/  served template assets (css, icons, webfonts, images)
```

`Warehouse.Infrastructure/Migrations/` is an **empty leftover**; real migrations live in `Warehouse.Infrastructure/Persistence/Migrations/`.

## Commands (verified against this checkout)

The two WIP-broken test projects are noted at the end of this file.

```powershell
# Inside the agent sandbox always add `-m:1 -nodeReuse:false`: MSBuild worker nodes need
# named pipes, otherwise the build dies in ~1 s with "Build FAILED … 0 Error(s)" and no diagnostics.
dotnet build Warehouse.slnx -m:1 -nodeReuse:false

# backend only (http://localhost:5189 in Development; https profile also 7269)
dotnet run --project Warehouse.Server

# frontend dev server: https://localhost:10243, proxies ^/endpoint -> http://localhost:5189
cd Warehouse.client; npm run dev

# frontend gates (build = type-check + bundle)
cd Warehouse.client; npm run type-check    # vue-tsc --build
cd Warehouse.client; npm run build
cd Warehouse.client; npm run lint          # oxlint + eslint, both --fix

# tests
dotnet test Warehouse.Application.Tests          # fast, pure in-memory + NSubstitute
dotnet test Warehouse.Server.Tests               # fast, controller/pipeline level
dotnet test Warehouse.IntegrationTests           # needs SQL Server LocalDB
dotnet test Warehouse.Infrastructure.Tests       # document tests; tagged ones need LibreOffice

# EF migration (DbContext factory reads env ConnectionStrings__DefaultConnection)
dotnet ef migrations add <Name> --project Warehouse.Infrastructure --startup-project Warehouse.Server
dotnet ef database update --project Warehouse.Infrastructure --startup-project Warehouse.Server
```

Toolchain present on this machine: .NET SDK 10.0.302, `dotnet-ef` 10.0.8, Node 24.21, npm 11.19, `(localdb)\MSSQLLocalDB`, LibreOffice at `C:\Program Files\LibreOffice\program\soffice.exe`.

## Runtime wiring

- `Program.cs`: Serilog → exception handlers → static files → Swagger (dev only) → HTTPS redirect → auth → `MapControllers()` → `MapFallbackToFile("/index.html")`.
- On startup, if a connection string **and** `IdentitySeed` section exist, the app runs `Database.MigrateAsync()` then `IIdentitySeeder` (schema auto-creates in dev).
- JSON enums are serialized **as strings** (`JsonStringEnumConverter`); frontend union types depend on it.
- All timestamps are UTC (`*Utc`, `ToUniversalTime()`); the UI renders Jalali.

## Configuration

- `Warehouse.Server/appsettings.json` — connection string, `IdentitySeed` (admin@hse.com / Admin123!), `Jwt` (480 min access / 30 day refresh), Serilog, `LibreOffice` limits.
- `appsettings.Development.json` — connection string only (Windows auth to `Warhouse_db` on `.`).
- These files hold **real credentials**: don't print them, don't change them unasked, never commit new secrets.

## Generated / noise — do not read or edit

`.test-output/`, `artifacts/`, `bin/`, `obj/`, `node_modules/`, `dist/`, `.vs/`, `.idea/`, `.playwright-cli/*`, `Warehouse.Server/logs/`.

## Files that are large — never read whole, grep first

| File(s) | What it is |
|---|---|
| `public/mophy/css/style.css` and `92143_mophy (1)/xhtml/css/style.css` (~1 MB each) | vendor template CSS — override in `src/assets/main.css`, never read |
| `src/assets/main.css` (~2 000 lines) | tokens at top, Mophy overrides ~700, dark theme ~1416, table stripes ~1919 |
| `views/Users.vue` 45 KB · `layouts/DashboardLayout.vue` 35 KB · `IdentityService.cs` 40 KB | DashboardLayout template starts line 452 |
| `ApplicationDbContext.cs` 32 KB | one `ConfigureXxx` per entity, auto-audit in `SaveChanges` |
| `GoodsIssuesView.vue` / `GoodsReceiptsView.vue` / `InvoicesView.vue` 30–37 KB | script first, template from ~line 450 |

Reliable grep patterns: `"public DbSet<"` / `ToTable("` for schema, `"\[Http"` for routes, `"\[Authorize(Policy"` for permissions, `"RuleFor("` for validation, `"Result<"` for handler contracts.

## Working tree state (as of the last review)

Branch `AddStockManagment`. Uncommitted WIP: **department receipt (برگشت از واحد)** being brought to parity with department delivery — new FluentValidation validators under `Features/Inventory/DepartmentReceipts/`, `Reason` (a `GoodsIssueExitReason`) added to domain + migration `20261110070310_AddReasonToDepartmentDeliveredTB`, big edits in `views/Inventory/department-documents/*`. Treat `DepartmentReciptFormModal.vue` (sic, typo in the filename) as in-flux.

**The WIP currently breaks two test projects** (production projects all compile): adding the required `reason` parameter to `SaveDepartmentDocumentItem` / `DepartmentReceipt.AddItem` left call sites unmigrated —
- `Warehouse.Application.Tests/Features/Inventory/DepartmentDocuments/DepartmentDocumentApplicationTests.cs`: ~34 `CS7036` (missing `reason` argument),
- `Warehouse.IntegrationTests/Persistence/DepartmentDocumentPersistenceTests.cs`: ~8 `CS1503` (positional `assetNumber`/`description` now land in the new `reason` slot).

So `dotnet build Warehouse.slnx` is red until those two files are updated; `dotnet test` on those projects cannot run yet. Production code, `Server.Tests` and `Infrastructure.Tests` build and run.

Known leftovers: `Warehouse.Server/Controllers/WeatherForecastController.cs` + `WeatherForecast.cs` are template scaffolding still routed; the client has no real test runner (`tests/currency.test.ts` is an orphan; there is no `npm test` script).
