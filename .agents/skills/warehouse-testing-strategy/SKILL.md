---
name: warehouse-testing-strategy
description: The four test projects of this repo and exactly what each one can prove — fake-unit-of-work MediatR tests, controller/pipeline tests with a fake auth scheme, real SQL Server LocalDB persistence and HTTP tests, and LibreOffice-dependent document tests. Includes the ready-made helpers to copy, how to run fast subsets, and the traps that make tests hang or pass for the wrong reason.
whenToUse: Adding tests for a new feature, fixing a red build, or deciding which project a test belongs to.
---

# Testing strategy

Four xUnit projects, all `net10.0`, SDK 18, xunit 2.9.3:

| Project | References | Talks to | Speed |
|---|---|---|---|
| `Warehouse.Application.Tests` | Application | NSubstitute fakes only | seconds |
| `Warehouse.Server.Tests` | Server | TestServer + fake auth, `ISender` substituted | seconds |
| `Warehouse.IntegrationTests` | Server + Infrastructure | **real SQL Server LocalDB**, real migrations, real seeder, real HTTP + JWT | tens of seconds |
| `Warehouse.Infrastructure.Tests` | Infrastructure | file system + **LibreOffice** for tagged tests | mixed |

`Warehouse.Server.Tests/AssemblyInfo.cs` sets `[assembly: CollectionBehavior(DisableTestParallelization = true)]`. Nothing else does — assume shared state (LocalDB database names, static fakes) needs care in the other projects.

## Application.Tests — handler-level

Helper: `TestSupport/ApplicationTestContext.cs` builds the real DI container via `services.AddApplication()`, then replaces `IUnitOfWork<Guid>`, `IIdentityService`, `IAuditTrailService`, `IUserAccessService`, `IInvoicePdfService` with `Substitute.For<...>()`, injects a fixed `TimeProvider`, and exposes `Sender` (MediatR) + `Mapper`. Use it with `await using`.

The usual pattern for a read/write handler:

```csharp
await using var context = new ApplicationTestContext();
var repo = Substitute.For<IRepositoryAsync<GoodsIssue, Guid>>();
repo.Entities.Returns(_ => issues.AsQueryable());
repo.CountAsync(Arg.Any<IQueryable<GoodsIssue>>(), Arg.Any<CancellationToken>())
    .Returns(call => call.Arg<IQueryable<GoodsIssue>>().Count());
repo.ToListAsync(...)… // mirror the LINQ operators the handler uses
context.UnitOfWork.Repository<GoodsIssue>().Returns(repo);
var result = await context.Sender.Send(new GetGoodsIssuesQuery());
```

`GoodsIssueInventoryTestData.Register` (`Features/Inventory/GoodsIssues/GoodsIssueInventoryTests.cs`) is the copyable in-memory repository: it wires `Entities`, `GetByIdAsync`, `CountAsync`, `ToListAsync`, `AddAsync` (appends to the list) and `DeleteAsync`. Many test classes carry their own private `Register(...)` overloads — follow the local style instead of inventing a shared framework.

Assertions cover: `Result.IsSuccess`, exact Persian messages, `context.UnitOfWork.Received(1).SaveAsync(...)` / `DidNotReceive()`, and entity state after the call. Validators are exercised by sending a command that violates a rule and asserting a `ValidationException` with the expected property name (`*ValidationTests.cs`).

## Server.Tests — HTTP surface without a database

- `Integration/TestWebApplicationFactory` removes `ISender` and registers a substitute singleton (so controller unit tests assert the exact MediatR message), replaces `IUserAccessService` with `TestUserAccessService`, and swaps authentication for `TestAuthenticationHandler`.
- Test auth scheme: send header `X-Test-User: anything` to authenticate, and `X-Test-Permissions: GoodsIssuesRead,GoodsIssuesCreate` to grant permissions (comma separated, `AppPermission` names). No token needed. `TestUserAccessService` reads permissions back out of the current principal — so the header is the whole authorization story.
- Controller tests (`Controllers/*.cs`) instantiate the controller directly and assert policy attributes/`Result` envelopes; `Integration/*PermissionTests.cs` do the end-to-end 200/403 matrix through HTTP.
- `Integration/ServerPipelineTests.cs` covers exception handlers (400 validation problem details, 409 concurrency).

## IntegrationTests — real SQL Server

`Infrastructure/FullStackWebApplicationFactory` creates a **unique LocalDB database per instance** (`Warehouse_IntegrationTests_{guid}` on `(localdb)\MSSQLLocalDB`), injects JWT + `IdentitySeed` settings, calls the real `Program.Main` (so migrations + `IdentitySeeder` run), and `EnsureDeleted()` on dispose. `InitializeDatabaseAsync()` must be awaited before seeding-dependent assertions. Known users: `admin.integration@example.com / Admin123!`, `user.integration@example.com / User123!` (constants on the factory).

Use this project when the behaviour depends on SQL semantics: unique indexes, `RowVersion`, serializable/deadlock retries, EF relationship fixup, migrations (e.g. `GoodsReceiptInventoryTests`, `WarehouseStockManagementTests`, `WarehouseTransferTests`, `EntityAuditPropertiesTests`, `GoodsIssueExitReasonMigrationTests`) and for true HTTP+JWT flows (`Identity/*`, `GoodsReceiptCreationTests`).

Prerequisite: SQL Server LocalDB installed. If it's missing, only this project fails — everything else still runs.

## Infrastructure.Tests — documents

`Documents/*Tests` build workbooks from the embedded templates and either assert on the generated XLSX structure or perform a real LibreOffice conversion. Real conversions are tagged `[Trait("Category", "LibreOfficeIntegration")]` and additionally skip unless `EXCEL_TO_PDF_LIBREOFFICE_PATH` is set for one test. Fast subset:

```powershell
dotnet test Warehouse.Infrastructure.Tests --filter 'Category!=LibreOfficeIntegration'
```

## Running

```powershell
dotnet test Warehouse.Application.Tests
dotnet test Warehouse.Server.Tests
dotnet test Warehouse.IntegrationTests          # LocalDB
dotnet test Warehouse.Infrastructure.Tests --filter 'Category!=LibreOfficeIntegration'
dotnet test Warehouse.slnx                       # everything, slowest

# single test / class
dotnet test Warehouse.Application.Tests --filter 'FullyQualifiedName~NegativeStockTests'
```

Frontend gates (there is only one Vitest-less test file, `tests/currency.test.ts`, and no runner configured — do not claim `npm test` works):

```powershell
cd Warehouse.client; npm run type-check; npm run build; npm run lint
```

## Which test to add for what

| Change | Add to |
|---|---|
| Domain rule / entity guard | `Warehouse.Application.Tests` (pure asserts, e.g. `NegativeStockTests`, `ConcurrencyEntityTests`) |
| New validator rule | `*ValidationTests.cs` in Application.Tests, assert `ValidationException` property + message |
| New handler branch / Persian error message | Application.Tests with `ApplicationTestContext` |
| New endpoint contract or policy attribute | Server.Tests (`Controllers/*`) + a `*PermissionTests.cs` 403 case |
| Stock math that must hold in SQL (uniqueness, concurrency, retries) | IntegrationTests/Persistence |
| Full login → call → refresh flow | IntegrationTests/Identity |
| PDF/Excel output | Infrastructure.Tests (tag LibreOffice-dependent ones) |
| Permission catalog edit | Application.Tests — `PermissionPolicyNamesTests` already enforces enum ↔ `Groups` parity |

## Traps

- `IUnitOfWork.Repository<T>()` on a substitute returns `null` unless configured; a missing stub surfaces as `NullReferenceException` deep in a handler.
- `IRepositoryAsync.Entities` is `AsNoTracking()` in production but whatever the fake says in tests — configure the fake as the handler's real LINQ chain (order matters: `CountAsync`/`ToListAsync` receive the *composed* query).
- Freeze time by passing a `TimeProvider` (ApplicationTestContext accepts one); never assert on `DateTimeOffset.UtcNow` directly.
- Integration tests are slow because each factory migrates a fresh DB; don't add a factory per test if a class-level fixture suffices, and never reuse the `Warehouse_IntegrationTests_*` name across tests.
- A handler that must not save asserts `DidNotReceive().SaveAsync(...)` — keep that assertion when refactoring.
- Persian strings in assertions are literal; when changing a user-facing message, grep the message text in tests first.
