---
name: warehouse-backend-feature-slice
description: Conventions and file-by-file recipe for adding or changing a backend feature in the Warehouse API — MediatR slice layout, Result/error mapping, FluentValidation, DataTable paging+filters, Contracts vs Commands, controllers, permissions, EF config/migrations, transactions and audit. Load before writing any C# in Warehouse.Application or Warehouse.Server.
whenToUse: Creating a new endpoint, command, query, validator, controller, contract, entity configuration or migration.
---

# Backend feature slice

## Dependency direction (never violate)

`Domain` ← `Application` ← `Infrastructure` ← `Server`.
- `Domain`: no packages. Entities have private setters + private parameterless ctor for EF; rules live in methods and throw `ArgumentException`/`InvalidOperationException`.
- `Application`: may use EF Core, MediatR, AutoMapper, FluentValidation, ClosedXML. Never sees `Infrastructure`.
- `Infrastructure`: implements `IUnitOfWork`, repositories, `IIdentityService`, PDF services, `IAuditTrailService`, `ICurrentUserContext`.
- `Server`: only translates HTTP ⇄ MediatR.

## Slice layout

```
Features/<Area>/<Feature>/
  Commands/<Name>/<Name>Command.cs          record + internal handler (same file is normal)
  Commands/<Name>/<Name>CommandValidator.cs internal sealed : AbstractValidator<T>
  Queries/<Name>/<Name>Query.cs             record, may derive DataTableParameters
  Queries/<Name>/<Name>QueryHandler.cs      when big; otherwise inline
  Queries/<Name>/<Name>Response.cs
  <Feature>Projection.cs                    shared IQueryable→DTO projection + ToSummary()
```

Copy from: `Features/Inventory/DepartmentReceipts/Commands/SaveDepartmentReceipt/` (write + transaction + stock sync + concurrency), `Features/Inventory/GoodsReceipts/Queries/GetGoodsReceipts/` (paged filters), `Features/MasterData/Warehouses/` (CRUD + validation-rules endpoint).

## Handler contract

- `: IRequest<Result<T>>`; handlers are `internal sealed` (assembly scanning).
- **Never throw for expected business failures** — return `Result.Error("پیام فارسی")`. `Result.Success(data, "پیام")` also carries user-facing Persian messages; they are trimmed/deduplicated in the ctor.
- `ValidationBehavior` runs every `IValidator<TRequest>` and **throws `ValidationException`**; the server maps it to `400 HttpValidationProblemDetails` keyed by property. Don't catch validation inside handlers.
- Domain `InvalidOperationException` is caught and re-emitted as `Result.Error(error.Message)`.
- Inject `TimeProvider` (registered singleton), never `DateTimeOffset.UtcNow`. Persist UTC only.
- All messages are Persian.

## Transactions & concurrency

- `IUnitOfWork<Guid>`: `Repository<T>()`, `SaveAsync`, `BeginSerializableTransaction`, `CommitTransaction`, `RollBackTransaction`.
- `IRepositoryAsync.Entities` is **`AsNoTracking()`**; reload with `GetByIdAsync` before mutating (EF relationship fixup then fills aggregate collections).
- Canonical order: begin serializable tx → validate references → mutate aggregate → `inventory.Synchronize…Async` → advance `ConcurrencyStamp` → `SaveAsync` → build summary → commit; `finally { if (!committed) rollback; }`.
- Documents inherit `ConcurrencyEntity<Guid>` (`ConcurrencyStamp`); stock rows use SQL `RowVersion` byte[]. Mismatch ⇒ `ConcurrencyMessages.Conflict` ⇒ 409.

## Paging & filters

- Query record inherits `Common/Models/Filtering/DataTableParameters` (`PaginationEnabled`, `PageNumber`, `PageSize`, `Search`, `SortBy`, `SortDescending`).
- Column filters: `TextFilter`, `NumericFilter<T>`, `DateFilter`, `InvoiceStatusFilter`, feature enums (`GoodsReceiptQuickFilter`). Validators in `Common/Validation/`, query-string appliers in `Common/Extensions/*FilterExtensions.cs`.
- Responses: `{ items, totalCount, filteredCount, pageNumber, pageSize }`.
- `PageSize` validated `1..100`; sorts are whitelisted; export/print re-page the query (batch ≤500) instead of raising the page size.

## Server side

- `[ApiController]`, `[Route("endpoint/<area>/<resource>")]`, kebab-case, `{id:guid}` constraints, primary-ctor `ISender sender` (+ `IAuthorizationService` for composite checks).
- Every action: `[Authorize(Policy = PermissionPolicyNames.…)]` (see `warehouse-auth-permissions`).
- Return `Ok(result)` / `BadRequest(result)` on the same `Result<T>` envelope with `[ProducesResponseType(typeof(Result<T>), 200)]`. PDF: `File(bytes, "application/pdf")`, mapping `TimeoutException`→504 and `ExcelToPdfConversionException`→503.
- Request bodies: `Server/Contracts/<Area>/*.cs` (`DataTableRequest` base) mapped by AutoMapper profiles (`Contracts/MasterData/MasterDataRequestMappingProfile.cs`) or explicit construction. Shared response models: `Application/Common/Models/<Area>/*Contracts.cs`.
- Filters/handlers in `Server/Infrastructure/`: FluentValidation→400; `DbUpdateConcurrencyException` **or SQL deadlock 1205**→409 with `ConcurrencyMessages.Conflict`; else 500 + `traceId`.
- `Program.cs` is the only composition root; `AddApplication(typeof(Program).Assembly)` also picks up Server mapping profiles.

## EF / persistence

- Schemas: **`Business`** (all business tables), **`Audit`** (`AuditTrails`), default for Identity (`Users`, `Roles`, …) + `RefreshTokens`. One `Configure<Entity>` per entity; quantities are `decimal(18,3)`.
- `SaveChanges` → `OnBeforeSaveChanges()`: stamps `CreatedOn/By`, `LastModifiedOn/By` on `AuditableEntity`, appends `AuditTrail` rows with column-level JSON (excluding `ConcurrencyStamp` and audit fields), and **throws if a `StockMovement` is Modified/Deleted**.
- New entity: `DbSet` + `Configure<T>` (table/schema/limits/indexes; FKs `Restrict` unless owned children `Cascade`) → `dotnet ef migrations add` → commit `.cs`, `.Designer.cs`, snapshot. Migrations run at startup in dev, so a bad snapshot breaks `dotnet run`.

## Adding one endpoint — order of work

1. Domain method/invariant.
2. Application slice (record, validator, handler, projection).
3. Server contract DTO + action + policy.
4. Permission trio (`AppPermission`, `PermissionPolicyNames` const + `Groups` with Persian label).
5. Frontend service + view (`warehouse-frontend-vue-patterns`).
6. Tests: Application (validator/handler), Server (policy/HTTP 403), Integration (SQL semantics).

## Pitfalls

- `GoodsReceiptItem.SetSupplier` stays null when `InvoiceStatus == HasInvoice`; invoice and supplier are mutually exclusive.
- `Invoice` is locked outside `UnderReview` — every mutation returns `Invoice.LockedMessage`.
- Jalali conversion uses `Asia/Tehran` (`Invoice.GetReceiptDate`), never local server time.
- JSON enums serialize as strings (`JsonStringEnumConverter`); client unions depend on it.
