using Warehouse.Domain.Policies;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Domain.Entities;
using Warehouse.Domain.Enums;
using Warehouse.Application.Common.Concurrency;

namespace Warehouse.Application.Features.Inventory;

public sealed class InventoryMovementService(IUnitOfWork<Guid> unitOfWork, TimeProvider clock)
    : IInventoryMovementService
{
    private readonly Dictionary<(Guid Warehouse, Guid Product), WarehouseStockBalance> _balances = [];
    private readonly Dictionary<Guid, List<StockMovement>> _history = [];

    public async Task<Result> SynchronizeGoodsIssueAsync(Guid documentId,
        IReadOnlyCollection<GoodsIssueItem> currentItems, CancellationToken cancellationToken)
    {
        if (currentItems.Any(item => !item.WarehouseId.HasValue || !item.ProductId.HasValue || item.Quantity <= 0))
            return Result.Error("برای خروج کالا، انبار، کالا و تعداد معتبر را مشخص کنید.");
        var movements = unitOfWork.Repository<StockMovement>();
        if (!_history.TryGetValue(documentId, out var history))
        {
            history = (await movements.ToListAsync(movements.Entities.Where(movement =>
                movement.MovementType == InventoryMovementType.GoodsIssue &&
                movement.SourceDocumentId == documentId), cancellationToken)).ToList();
            _history[documentId] = history;
        }

        // Never infer historical inventory from the old document's warehouse alone.
        var previous = history.GroupBy(m => (SourceLineId: (Guid?)m.SourceLineId, m.WarehouseId, m.ProductId))
            .ToDictionary(group => group.Key, group => group.Sum(m => m.QuantityDelta));

        // Goods issue removes stock: target delta is -quantity.
        // Normalize ProductId to non-nullable Guid so keys match `previous`.
        var desired = currentItems
            .Where(item => item.WarehouseId.HasValue && item.ProductId.HasValue)
            .ToDictionary(
                item => (SourceLineId: (Guid?)item.Id,
                         WarehouseId: item.WarehouseId!.Value,
                         ProductId: item.ProductId!.Value),
                item => item.Quantity);

        var changes = previous.Keys.Union(desired.Keys)
            .Select(key => (Key: key, Delta: -desired.GetValueOrDefault(key) - previous.GetValueOrDefault(key)))
            .Where(change => change.Delta != 0)
            .ToArray();
        if (changes.Length == 0) return Result.Success();

        var pending = new List<(WarehouseStockBalance Balance, decimal Delta)>();
        // Stable lock order reduces contention between documents touching the same warehouses.
        foreach (var group in changes
                     .GroupBy(change => (Warehouse: change.Key.WarehouseId, Product: change.Key.ProductId))
                     .OrderBy(group => group.Key.Warehouse)
                     .ThenBy(group => group.Key.Product))
        {
            var balance = await LoadBalanceAsync(group.Key.Warehouse, group.Key.Product, cancellationToken)
                ?? await AddBalanceAsync(group.Key.Warehouse, group.Key.Product, cancellationToken);
            var delta = group.Sum(change => change.Delta);
            if (!StockQuantityPolicy.Current.Allows(checked(balance.Quantity + delta)))
                return Result.Error("موجودی کالای انتخاب‌شده در انبار برای این خروج کافی نیست.");
            pending.Add((balance, delta));
        }

        // Occurrence is the actual application time, never the backdated issue date.
        var now = clock.GetUtcNow();
        foreach (var change in changes)
        {
            var key = change.Key;
            var prior = history.LastOrDefault(m => m.SourceLineId == key.SourceLineId &&
                m.WarehouseId == key.WarehouseId && m.ProductId == key.ProductId &&
                !history.Any(reversal => reversal.ReversedMovementId == m.Id));
            var operationId = Guid.NewGuid();
            var entry = prior is null
                ? new StockMovement(key.WarehouseId, key.ProductId, change.Delta,
                    InventoryMovementType.GoodsIssue, operationId, now, documentId, key.SourceLineId)
                : change.Delta == -prior.QuantityDelta
                    ? prior.CreateReversal(operationId, now, "اصلاح اثر سند خروج کالا")
                    : prior.CreateCorrection(change.Delta, operationId, now, "اصلاح اثر سند خروج کالا");
            await movements.AddAsync(entry, cancellationToken);
            history.Add(entry);
        }
        foreach (var (balance, delta) in pending) balance.ApplyDelta(delta);
        return Result.Success();
    }

    public Task<Result> SynchronizeDepartmentDeliveryAsync(Guid documentId, Guid warehouseId,
        IReadOnlyCollection<DepartmentDeliveryItem> currentItems, CancellationToken token) =>
        SynchronizeDepartmentDocumentAsync(documentId, warehouseId, InventoryMovementType.DepartmentDelivery,
            currentItems.Select(item => new DepartmentInventoryLine(item.Id, item.ProductId, item.Quantity, item.Description)).ToArray(), token);

    public Task<Result> SynchronizeDepartmentReceiptAsync(Guid documentId, Guid warehouseId,
        IReadOnlyCollection<DepartmentReceiptItem> currentItems, CancellationToken token) =>
        SynchronizeDepartmentDocumentAsync(documentId, warehouseId, InventoryMovementType.DepartmentReceipt,
            currentItems.Select(item => new DepartmentInventoryLine(item.Id, item.ProductId, item.Quantity, item.Description)).ToArray(), token);

    private readonly Dictionary<(InventoryMovementType Type, Guid Document), List<StockMovement>> _departmentHistory = [];
    private sealed record DepartmentInventoryLine(Guid Id, Guid ProductId, decimal Quantity, string? Description);

    private async Task<Result> SynchronizeDepartmentDocumentAsync(Guid documentId, Guid warehouseId,
        InventoryMovementType type, IReadOnlyCollection<DepartmentInventoryLine> currentItems, CancellationToken token)
    {
        if (documentId == Guid.Empty || warehouseId == Guid.Empty || currentItems.Any(item =>
                item.Id == Guid.Empty || item.ProductId == Guid.Empty || item.Quantity <= 0 ||
                item.Quantity > 999999999999999.999m || decimal.Round(item.Quantity, 3) != item.Quantity || item.Description?.Length > 1000) ||
            currentItems.Select(item => item.Id).Distinct().Count() != currentItems.Count)
            return Result.Error("اطلاعات سند، انبار یا ردیف‌های کالا معتبر نیست.");
        var movements = unitOfWork.Repository<StockMovement>();
        var historyKey = (type, documentId);
        if (!_departmentHistory.TryGetValue(historyKey, out var history))
        {
            history = (await movements.ToListAsync(movements.Entities.Where(movement =>
                movement.MovementType == type && movement.SourceDocumentId == documentId), token)).ToList();
            _departmentHistory[historyKey] = history;
        }
        var previous = history.GroupBy(entry => (entry.SourceLineId, entry.WarehouseId, entry.ProductId))
            .ToDictionary(group => group.Key, group => group.Sum(entry => entry.QuantityDelta));
        var direction = type == InventoryMovementType.DepartmentDelivery ? -1 : 1;
        var desired = currentItems.ToDictionary(item =>
            (SourceLineId: (Guid?)item.Id, WarehouseId: warehouseId, item.ProductId), item => direction * item.Quantity);
        var changes = previous.Keys.Union(desired.Keys)
            .Select(key => (Key: key, Delta: desired.GetValueOrDefault(key) - previous.GetValueOrDefault(key)))
            .Where(change => change.Delta != 0).ToArray();
        if (changes.Length == 0) return Result.Success();

        var pending = new List<(Guid Warehouse, Guid Product, WarehouseStockBalance? Balance, decimal Delta)>();
        foreach (var group in changes.GroupBy(change => (Warehouse: change.Key.WarehouseId, Product: change.Key.ProductId))
                     .OrderBy(group => group.Key.Warehouse).ThenBy(group => group.Key.Product))
        {
            var balance = await LoadBalanceAsync(group.Key.Warehouse, group.Key.Product, token);
            var delta = group.Sum(change => change.Delta);
            var next = checked((balance?.Quantity ?? 0) + delta);
            if (!StockQuantityPolicy.Current.Allows(next))
                return Result.Error("این تغییر باعث منفی شدن موجودی انبار می‌شود.");
            if (next < -999999999999999.999m || next > 999999999999999.999m)
                return Result.Error("موجودی پس از ثبت سند از محدوده مجاز خارج می‌شود.");
            pending.Add((group.Key.Warehouse, group.Key.Product, balance, delta));
        }

        var now = clock.GetUtcNow();
        var label = type == InventoryMovementType.DepartmentDelivery ? "تحویل کالا به واحد" : "برگشت کالا از واحد";
        var descriptions = currentItems.ToDictionary(item => item.Id, item => item.Description);
        foreach (var change in changes)
        {
            var key = change.Key;
            var prior = history.LastOrDefault(entry => entry.SourceLineId == key.SourceLineId &&
                entry.WarehouseId == key.WarehouseId && entry.ProductId == key.ProductId &&
                !history.Any(reversal => reversal.ReversedMovementId == entry.Id));
            var operation = Guid.NewGuid();
            var entry = prior is null
                ? new StockMovement(key.WarehouseId, key.ProductId, change.Delta, type, operation, now,
                    documentId, key.SourceLineId, key.SourceLineId.HasValue
                        ? descriptions.GetValueOrDefault(key.SourceLineId.Value) ?? label : label)
                : change.Delta == -prior.QuantityDelta
                    ? prior.CreateReversal(operation, now, $"اصلاح اثر سند {label}")
                    : prior.CreateCorrection(change.Delta, operation, now, $"اصلاح اثر سند {label}");
            await movements.AddAsync(entry, token);
            history.Add(entry);
        }
        foreach (var change in pending)
        {
            var balance = change.Balance ?? await AddBalanceAsync(change.Warehouse, change.Product, token);
            balance.ApplyDelta(change.Delta);
        }
        return Result.Success();
    }


    public async Task<Result> TransferBetweenWarehousesAsync(Guid transferId, Guid sourceWarehouseId,
        Guid destinationWarehouseId, IReadOnlyCollection<WarehouseTransferItem> items,
        string? description, CancellationToken token)
    {
        if (transferId == Guid.Empty || sourceWarehouseId == Guid.Empty || destinationWarehouseId == Guid.Empty ||
            sourceWarehouseId == destinationWarehouseId)
            return Result.Error("انبار مبدأ و مقصد معتبر و متفاوت را انتخاب کنید.");
        if (items is null || items.Count is 0 or > 100 || items.Any(item => item is null ||
                item.ProductId == Guid.Empty || item.Quantity <= 0 || item.Quantity > 999999999999999.999m ||
                decimal.Round(item.Quantity, 3) != item.Quantity) || items.Select(item => item.ProductId).Distinct().Count() != items.Count)
            return Result.Error("کالاها و تعداد انتقال معتبر نیستند؛ کالاهای تکراری را حذف کنید.");
        description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (description?.Length > 1000) return Result.Error("توضیحات حداکثر ۱۰۰۰ نویسه باشد.");
        var movements = unitOfWork.Repository<StockMovement>();
        var previous = await movements.ToListAsync(movements.Entities.Where(movement =>
            movement.SourceDocumentId == transferId && movement.MovementType == InventoryMovementType.WarehouseTransfer), token);
        if (previous.Count > 0)
        {
            // A retry of the same request must not move stock twice.
            var matches = previous.Count == items.Count * 2 && items.All(item =>
                previous.Count(entry => entry.ProductId == item.ProductId && entry.WarehouseId == sourceWarehouseId &&
                    entry.QuantityDelta == -item.Quantity && entry.Description == description) == 1 &&
                previous.Count(entry => entry.ProductId == item.ProductId && entry.WarehouseId == destinationWarehouseId &&
                    entry.QuantityDelta == item.Quantity && entry.Description == description) == 1);
            return matches ? Result.Success("انتقال قبلاً ثبت شده است؛ موجودی دوباره تغییر نکرد.")
                : Result.Error("شناسه این انتقال قبلاً با اطلاعات دیگری ثبت شده است؛ فرم انتقال جدید را باز کنید.");
        }

        var warehouses = unitOfWork.Repository<StorageWarehouse>();
        if (await warehouses.CountAsync(warehouses.Entities.Where(warehouse =>
                warehouse.Id == sourceWarehouseId || warehouse.Id == destinationWarehouseId), token) != 2)
            return Result.Error("انبار مبدأ یا مقصد پیدا نشد.");
        var ids = items.Select(item => item.ProductId).ToArray();
        var products = unitOfWork.Repository<Product>();
        if (await products.CountAsync(products.Entities.Where(product => ids.Contains(product.Id)), token) != ids.Length)
            return Result.Error("یک یا چند کالای انتخاب‌شده پیدا نشد.");

        var pending = new List<(Guid WarehouseId, Guid ProductId, WarehouseStockBalance? Balance, decimal Delta)>();
        // All transfers acquire balances in the same order, including transfers in opposite directions.
        foreach (var warehouseId in new[] { sourceWarehouseId, destinationWarehouseId }.Order())
        foreach (var item in items.OrderBy(item => item.ProductId))
        {
            var balance = await LoadBalanceAsync(warehouseId, item.ProductId, token);
            var delta = warehouseId == sourceWarehouseId ? -item.Quantity : item.Quantity;
            var next = checked((balance?.Quantity ?? 0) + delta);
            if (!StockQuantityPolicy.Current.Allows(next))
                return Result.Error("این انتقال باعث منفی شدن موجودی انبار می‌شود.");
            if (next < -999999999999999.999m || next > 999999999999999.999m)
                return Result.Error("موجودی پس از انتقال از محدوده مجاز خارج می‌شود.");
            pending.Add((warehouseId, item.ProductId, balance, delta));
        }

        var now = clock.GetUtcNow();
        var lineIds = items.ToDictionary(item => item.ProductId, _ => Guid.NewGuid());
        foreach (var change in pending)
        {
            var balance = change.Balance ?? await AddBalanceAsync(change.WarehouseId, change.ProductId, token);
            balance.ApplyDelta(change.Delta);
            await movements.AddAsync(new StockMovement(change.WarehouseId, change.ProductId, change.Delta,
                InventoryMovementType.WarehouseTransfer, Guid.NewGuid(), now, transferId,
                lineIds[change.ProductId], description), token);
        }
        return Result.Success("انتقال بین انبارها با موفقیت ثبت شد.");
    }


    public async Task<Result> RegisterOpeningBalancesAsync(Guid warehouseId,
        IReadOnlyCollection<OpeningStockItem> items, CancellationToken cancellationToken)
    {
        var ids = items.Select(item => item.ProductId).ToArray();
        var products = unitOfWork.Repository<Product>();
        if (await products.CountAsync(products.Entities.Where(product => ids.Contains(product.Id)), cancellationToken) != ids.Length)
            return Result.Error("یک یا چند کالای انتخاب‌شده پیدا نشد.");
        var movements = unitOfWork.Repository<StockMovement>();
        if (await movements.CountAsync(movements.Entities.Where(movement =>
                movement.WarehouseId == warehouseId && ids.Contains(movement.ProductId)), cancellationToken) > 0)
            return Result.Error("یک یا چند کالا قبلاً موجودی اولیه یا گردش موجودی داشته‌اند؛ از اصلاح موجودی استفاده کنید.");

        var pending = new List<(WarehouseStockBalance Balance, decimal Quantity)>();
        foreach (var item in items.OrderBy(item => item.ProductId))
        {
            var balance = await LoadBalanceAsync(warehouseId, item.ProductId, cancellationToken);
            if (balance?.Quantity > 0)
                return Result.Error("این کالا دارای موجودی است؛ از اصلاح موجودی استفاده کنید.");
            if (item.Quantity == 0) continue; // Zero does not reserve an opening balance or create any row.
            balance ??= await AddBalanceAsync(warehouseId, item.ProductId, cancellationToken);
            pending.Add((balance, item.Quantity));
        }
        foreach (var (balance, quantity) in pending)
        {
            await movements.AddAsync(new StockMovement(warehouseId, balance.ProductId, quantity,
                InventoryMovementType.OpeningBalance, Guid.NewGuid(), clock.GetUtcNow()), cancellationToken);
            balance.ApplyDelta(quantity);
        }
        return Result.Success(pending.Count == 0 ? "مقادیر صفر نادیده گرفته شدند؛ موجودی تغییری نکرد." : "موجودی اولیه با موفقیت ثبت شد.");
    }

    public async Task<Result> AdjustStockAsync(Guid warehouseId, Guid productId, decimal newQuantity,
        decimal expectedQuantity, byte[]? rowVersion, string reason, CancellationToken cancellationToken)
    {
        var products = unitOfWork.Repository<Product>();
        if (await products.CountAsync(products.Entities.Where(product => product.Id == productId), cancellationToken) != 1)
            return Result.Error("کالای انتخاب‌شده پیدا نشد.");
        var balance = await LoadBalanceAsync(warehouseId, productId, cancellationToken);
        if ((balance?.Quantity ?? 0) != expectedQuantity ||
            (balance is null ? rowVersion is not null : rowVersion is null || !balance.RowVersion.SequenceEqual(rowVersion)))
            return Result.Error(ConcurrencyMessages.Conflict);
        if (!StockQuantityPolicy.Current.Allows(newQuantity))
            return Result.Error("موجودی انبار نمی‌تواند منفی شود.");
        var delta = newQuantity - (balance?.Quantity ?? 0);
        if (delta == 0) return Result.Success("موجودی تغییری نکرد؛ گردش جدیدی ثبت نشد.");
        balance ??= await AddBalanceAsync(warehouseId, productId, cancellationToken);
        await unitOfWork.Repository<StockMovement>().AddAsync(new StockMovement(warehouseId, productId,
            delta, InventoryMovementType.Adjustment, Guid.NewGuid(), clock.GetUtcNow(), description: reason), cancellationToken);
        balance.ApplyDelta(delta);
        return Result.Success("موجودی کالا با موفقیت اصلاح شد.");
    }

    private async Task<WarehouseStockBalance?> LoadBalanceAsync(Guid warehouseId, Guid productId, CancellationToken token)
    {
        if (_balances.TryGetValue((warehouseId, productId), out var cached)) return cached;
        var repository = unitOfWork.Repository<WarehouseStockBalance>();
        var stored = await repository.ToListAsync(repository.Entities.Where(balance =>
            balance.WarehouseId == warehouseId && balance.ProductId == productId), token);
        if (stored.Count == 0) return null;
        var balance = (await repository.GetByIdAsync(stored.Single().Id, token))!;
        _balances[(warehouseId, productId)] = balance;
        return balance;
    }

    private async Task<WarehouseStockBalance> AddBalanceAsync(Guid warehouseId, Guid productId, CancellationToken token)
    {
        var balance = new WarehouseStockBalance(warehouseId, productId);
        await unitOfWork.Repository<WarehouseStockBalance>().AddAsync(balance, token);
        _balances[(warehouseId, productId)] = balance;
        return balance;
    }

    public async Task<Result> SynchronizeGoodsReceiptAsync(Guid documentId,
        IReadOnlyCollection<GoodsReceiptItem> currentItems, CancellationToken cancellationToken)
    {
        var movements = unitOfWork.Repository<StockMovement>();
        if (!_history.TryGetValue(documentId, out var history))
        {
            history = (await movements.ToListAsync(movements.Entities.Where(movement =>
                movement.MovementType == InventoryMovementType.GoodsReceipt &&
                movement.SourceDocumentId == documentId), cancellationToken)).ToList();
            _history[documentId] = history;
        }

        // Never infer historical inventory from the old document's warehouse alone.
        var previous = history.GroupBy(m => (m.SourceLineId, m.WarehouseId, m.ProductId))
            .ToDictionary(group => group.Key, group => group.Sum(m => m.QuantityDelta));
        var desired = currentItems.Where(item => item.WarehouseId.HasValue)
            .ToDictionary(item => (SourceLineId: (Guid?)item.Id, WarehouseId: item.WarehouseId!.Value, ProductId: item.ProductId), item => item.Quantity);
        var changes = previous.Keys.Union(desired.Keys).Select(key =>
            (Key: key, Delta: desired.GetValueOrDefault(key) - previous.GetValueOrDefault(key)))
            .Where(change => change.Delta != 0).ToArray();
        if (changes.Length == 0) return Result.Success();

        var pending = new List<(WarehouseStockBalance Balance, decimal Delta)>();
        // Stable lock order reduces contention between documents touching the same warehouses.
        foreach (var group in changes.GroupBy(change => (Warehouse: change.Key.WarehouseId, Product: change.Key.ProductId))
                     .OrderBy(group => group.Key.Warehouse).ThenBy(group => group.Key.Product))
        {
            var balance = await LoadBalanceAsync(group.Key.Warehouse, group.Key.Product, cancellationToken)
                ?? await AddBalanceAsync(group.Key.Warehouse, group.Key.Product, cancellationToken);
            var delta = group.Sum(change => change.Delta);
            if (!StockQuantityPolicy.Current.Allows(checked(balance.Quantity + delta)))
                return Result.Error("ویرایش یا حذف سند باعث منفی شدن موجودی انبار می‌شود.");
            pending.Add((balance, delta));
        }

        // Occurrence is the actual application time, never the backdated receipt date.
        var now = clock.GetUtcNow();
        foreach (var change in changes)
        {
            var key = change.Key;
            var prior = history.LastOrDefault(m => m.SourceLineId == key.SourceLineId &&
                m.WarehouseId == key.WarehouseId && m.ProductId == key.ProductId &&
                !history.Any(reversal => reversal.ReversedMovementId == m.Id));
            var operationId = Guid.NewGuid();
            var entry = prior is null
                ? new StockMovement(key.WarehouseId, key.ProductId, change.Delta,
                    InventoryMovementType.GoodsReceipt, operationId, now, documentId, key.SourceLineId)
                : change.Delta == -prior.QuantityDelta
                    ? prior.CreateReversal(operationId, now, "اصلاح اثر سند ورود کالا")
                    : prior.CreateCorrection(change.Delta, operationId, now, "اصلاح اثر سند ورود کالا");
            await movements.AddAsync(entry, cancellationToken);
            history.Add(entry);
        }
        foreach (var (balance, delta) in pending) balance.ApplyDelta(delta);
        return Result.Success();
    }
}
