---
name: warehouse-inventory-domain-rules
description: The inventory invariants of this system — append-only stock ledger, balance rows, reversal vs correction, negative-stock policy, quantity precision, document flows (receipt/invoice/issue/department delivery/receipt/transfer), finalization and invoice locking, idempotent transfers, opening balance vs adjustment, FK linking of returns. Load before touching anything that changes stock or document state.
whenToUse: Editing stock services, document entities/commands, invoices, finalization, department documents, transfers, opening balances or adjustments; or diagnosing wrong quantities/history.
---

# Inventory domain rules

Two document families share one stock ledger:

| Family | Documents | Stock effect |
|---|---|---|
| Purchase flow | `GoodsReceipt` ⇄ `Invoice`; `GoodsIssue` | receipt `+`, issue `−` |
| Department flow | `DepartmentDelivery` / `DepartmentReceipt` | delivery `−`, receipt `+` |
| Manual | opening balance, adjustment, warehouse transfer | `+`/`−` |

## Ledger (must not break)

- `StockMovement` is **append-only**: `(WarehouseId, ProductId, QuantityDelta, MovementType, OperationId, OccurredAtUtc, SourceDocumentId?, SourceLineId?, Description?, ReversedMovementId?)`, `OperationId` unique. `ApplicationDbContext` **throws** if a movement is modified or deleted.
- `WarehouseStockBalance` = current quantity per `(WarehouseId, ProductId)`, unique index + SQL `RowVersion`. Reads never sum the whole history.
- `InventoryMovementType`: `GoodsReceipt=1, GoodsIssue=2, DepartmentDelivery=3, DepartmentReceipt=4, OpeningBalance=5, Adjustment=6, WarehouseTransfer=7`.
- Direction enforced in the ctor: receipts/department-receipts/opening positive; issues/department-deliveries negative; `Adjustment` requires a description; zero delta rejected.
- Corrections never rewrite history: `CreateReversal` (exact inverse) / `CreateCorrection` (incremental) both need a **new** `OperationId` and keep `SourceDocumentId/SourceLineId`.
- `OccurredAtUtc` is the **application** time (`TimeProvider.GetUtcNow()`), never the backdated document date.

### `IInventoryMovementService` — the only write path

`Features/Inventory/InventoryMovementService.cs`. Methods: `SynchronizeGoodsReceiptAsync`, `SynchronizeGoodsIssueAsync`, `SynchronizeDepartmentDeliveryAsync`, `SynchronizeDepartmentReceiptAsync`, `TransferBetweenWarehousesAsync`, `RegisterOpeningBalancesAsync`, `AdjustStockAsync`.

Every sync method:
1. `previous` = sum of recorded deltas per `(SourceLineId, WarehouseId, ProductId)`; `desired` = current document lines; `changes` = difference. No changes ⇒ `Result.Success()` and **nothing is written** (editing a document without quantity change is free).
2. Group per `(Warehouse, Product)`, **ordered by Warehouse then Product** (stable lock order), validate results, collect into `pending`.
3. Write one movement per change, then `balance.ApplyDelta(delta)` in memory. The caller saves inside a serializable transaction.

Consequences: changing a line's warehouse is a move (reverse on the old pair, forward on the new) — never infer history from the document's current warehouse; removing a line reverses it; changing quantity creates reversal-or-correction. Quantities must satisfy `decimal.Round(q, 3) == q` and `|q| ≤ 999999999999999.999`.

## Negative stock

`Domain/Policies/StockQuantityPolicy.cs` is the single switch: `Current = new(AllowNegativeStock: true)`. `WarehouseStockBalance.ApplyDelta` and all service checks call `EnsureAllowed`. Flipping that boolean flips the system. Guards: `NegativeStockTests`, `GoodsIssueNegativeStockTests`, `WarehouseStockManagementTests`.

## Purchase flow

**Goods receipt** — header `EnteredAtUtc`, `Description`, `DelivererId` (`Person`), `PageNumber` (required); supplier is derived from the first item's invoice (`[NotMapped]`). Item: `ProductId`, optional `WarehouseId` (**null ⇒ no stock effect**, legacy rows), `Quantity > 0`, `ReceiptNumber`, `RequestNumber`, `SortOrder`.
Invoice duality: `InvoiceStatus` is `DoesNotHave | HasInvoice` (null = not entered). With `HasInvoice` the item points at an `Invoice` and **its supplier is forced null**; otherwise a free `SupplierId` applies — `SetReceiptInvoice`/`SetSupplier` enforce it. Rows are edited by id; `UpdateReceiptNumber` touches only that field.

**Invoice** — identity is `(InvoiceNumber, SupplierId, ReceiptDate)`, unique index. `ReceiptDate` is derived from `EnteredAtUtc` in `Asia/Tehran` on creation (`GetReceiptDate`) and is immutable afterwards. `ProcessingStatus`: `UnderReview → SentToFinance → FinanceApproved`; `IsLocked` whenever not `UnderReview` and every mutation must fail with `Invoice.LockedMessage`. Reopen needs `InvoicesReopen` (`ChangeInvoiceStatusCommand`, `UpdateInvoiceDetailsCommand`, `InvoiceEditGuard`). Delete only empty, never-sent invoices (`InvoicesDelete`).

**Goods issue** — header `IssueNumber` (unique), `IssuedAtUtc`, `IssuerId`, optional `WarehouseId`, `IsFinalized`. Item: optional `ProductId` (null for historical/imported rows), `ProductCode` snapshot, `Quantity > 0`, `AssetNumber`, `DestinationId` (`GoodsIssueDestination`), `ShippingLocationId` (a `Supplier` used as shipping location), `DeliveringUnit`, `Description`, `SortOrder`, `ReturnAtUtc`.
Exit reason: `GoodsIssueExitReason` (`Sample, Purchase, Sale, Services, Consignment, Repair, Other, Charge, NotApproved`); legacy free text is preserved in `ExitReason` and parsed by `GoodsIssueExitReasonParser` (Persian + English aliases). `IsReturnable` gates `ReturnAtUtc`.
Stock needs `WarehouseId`, `ProductId`, `Quantity > 0` on **every** line, else the sync returns a Persian error. Finalization is toggled by `SetGoodsIssueFinalizationCommand` (`GoodsIssuesFinalize`/`GoodsIssuesReopen`) and `GoodsIssueEditGuard` blocks edits of finalized documents.
Return link: `GoodsReceiptItem.GoodsIssueItemId` (عودت — a return creates a receipt line linked to the original issue line). Logic in `GoodsIssueLinkRules` / `LinkGoodsIssueItemCommand`; deleting an issue must not orphan receipts (`DeleteGoodsIssueLinkTests`).

## Department flow

`DepartmentDelivery` (goods out to an internal `Department`) and `DepartmentReceipt` (goods back) are `ConcurrencyEntity<Guid>` aggregates: `DocumentNumber` (auto `99/#####` on create via `NextDepartmentDocumentNumber`; `GET …/next-number` previews), `Date`, `WarehouseId`, `DepartmentId`, person ref (`ReceiverPersonId` / `DelivererPersonId`), `Description`, ≤100 item rows via `AddItem/UpdateItem/RemoveItem`. Items: `ProductId`, `Quantity > 0`, `AssetNumber`, `Description`; receipt items also carry `Reason` (`GoodsIssueExitReason`). Stock goes through the same service (− / +). Shared validation: `DepartmentDocuments/DepartmentDocumentValidation.cs`. Frontend: deliveries use `DepartmentDocumentsView.vue`; receipts were split out to `DepartmentReceiptViewCom.vue` (WIP).

## Transfers, opening balances, adjustments

- `TransferBetweenWarehousesAsync(transferId, …)` is **idempotent by `transferId`**: identical retry ⇒ success without stock movement; same id with different payload ⇒ error. Writes exactly `2 × items` movements (`−q` source, `+q` destination); ≤100 distinct products; source ≠ destination; warehouses and products must exist.
- Opening balance: only if the pair has **no** previous movement and no positive balance; zero quantities are skipped and reserve nothing; any bad row rejects the whole request (≤100 rows).
- Adjustment: `delta = newQuantity − current`; requires `expectedQuantity` + `RowVersion` to match (missing balance ⇒ 0 / null); Persian `reason` → `Description`; zero delta writes nothing.
- Version/transaction conflicts ⇒ `ConcurrencyMessages.Conflict` ⇒ 409; the UI refreshes the row (the stock list accepts a `productId` re-read parameter for exactly that).

## Audit

Every business entity is `AuditableEntity`; `SaveChanges` writes one `Audit/AuditTrails` row per add/modify/delete with column-level old/new JSON (no `ConcurrencyStamp`, no audit fields). UI: `AuditLogsController` → `GetAuditTrailsQuery`; per-item history: `GetGoodsReceiptItemHistoryQuery`, filtered by `GoodsReceiptColumnAccess`.
