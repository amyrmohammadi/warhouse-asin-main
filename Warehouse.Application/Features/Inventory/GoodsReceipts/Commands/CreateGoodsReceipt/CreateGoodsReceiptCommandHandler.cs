using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Common;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.GoodsReceipts.Commands.CreateGoodsReceipt;

internal sealed class CreateGoodsReceiptCommandHandler(IUnitOfWork<Guid> unitOfWork, Common.Interfaces.IInventoryMovementService inventory)
    : IRequestHandler<CreateGoodsReceiptCommand, Result<GoodsReceiptSummary>>
{
    public async Task<Result<GoodsReceiptSummary>> Handle(
        CreateGoodsReceiptCommand request,
        CancellationToken cancellationToken)
    {
        return await SaveAsync(request, cancellationToken);
    }

    internal async Task<Result<GoodsReceiptSummary>> SaveAsync(
        CreateGoodsReceiptCommand request, CancellationToken cancellationToken,
        GoodsReceipt? existing = null, bool updateInitial = true, bool updateInvoice = true,
        bool updateReceipt = true, bool updateWarehouse = false)
    {
        await unitOfWork.BeginSerializableTransaction(cancellationToken);
        try
        {
            var itemRepository = unitOfWork.Repository<GoodsReceiptItem>();
            var oldItems = existing is null ? [] : await itemRepository.ToListAsync(
                itemRepository.Entities.Where(item => item.GoodsReceiptId == existing.Id)
                    .OrderBy(item => item.SortOrder).ThenBy(item => item.Id), cancellationToken);
            var matchedItems = Invoices.InvoiceEditGuard.MatchItems(request.Items, oldItems);
            var previousInvoiceIds = oldItems.Where(item => item.InvoiceId.HasValue)
                .Select(item => item.InvoiceId!.Value).Distinct().ToArray();
            if (updateInitial && request.Items.Zip(matchedItems).Any(pair =>
                pair.Second?.GoodsIssueItemId.HasValue == true && pair.First.ProductId != pair.Second.ProductId))
            {
                await unitOfWork.RollBackTransaction(cancellationToken);
                return Result<GoodsReceiptSummary>.Error(GoodsIssues.GoodsIssueLinkRules.ProductChangeMessage);
            }
            var requestedIds = request.Items.Where(item => item.Id.HasValue).Select(item => item.Id!.Value).ToArray();
            if (requestedIds.Distinct().Count() != requestedIds.Length ||
                requestedIds.Any(id => oldItems.All(item => item.Id != id)))
            {
                await unitOfWork.RollBackTransaction(cancellationToken);
                return Result<GoodsReceiptSummary>.Error("شناسه ردیف‌های سند معتبر نیست.");
            }
            if (existing is not null && !await Invoices.InvoiceEditGuard.CanUpdateReceiptAsync(unitOfWork, existing,
                    request, oldItems, updateInitial, updateInvoice, updateReceipt, updateWarehouse, cancellationToken))
            {
                await unitOfWork.RollBackTransaction(cancellationToken);
                return Result<GoodsReceiptSummary>.Error(Invoice.LockedMessage);
            }
            var receiptRepository = unitOfWork.Repository<GoodsReceipt>();
            var normalizedPageNumber = request.PageNumber.Trim();
            var duplicatePageNumberCount = await receiptRepository.CountAsync(
                receiptRepository.Entities.Where(receipt =>
                    receipt.PageNumber == normalizedPageNumber &&
                    (existing == null || receipt.Id != existing.Id)),
                cancellationToken);
            if (duplicatePageNumberCount > 0)
            {
                await unitOfWork.RollBackTransaction(cancellationToken);
                return Result<GoodsReceiptSummary>.Error(
                    $"شماره صفحه «{normalizedPageNumber}» قبلاً ثبت شده است. " +
                    "همان شماره صفحه را در فهرست ورودی کالا پیدا کنید و کالای جدید را به همان سند اضافه کنید.");
            }

            var (deliverer, delivererError) = await ResolveDelivererAsync(
                request.DelivererId,
                request.DelivererFullName,
                cancellationToken);
            if (delivererError is not null)
            {
                await unitOfWork.RollBackTransaction(cancellationToken);
                return Result<GoodsReceiptSummary>.Error(delivererError);
            }

            var resolvedItems = await ResolveProductsAsync(request.Items, cancellationToken);
            if (!resolvedItems.IsSuccess)
            {
                await unitOfWork.RollBackTransaction(cancellationToken);
                return Result<GoodsReceiptSummary>.Error(resolvedItems.Messages);
            }

            var warehouseRepository = unitOfWork.Repository<StorageWarehouse>();
            var warehouseIds = request.Items.Where(item => item.WarehouseId.HasValue).Select(item => item.WarehouseId!.Value).Distinct().ToArray();
            var warehouses = await warehouseRepository.ToListAsync(
                warehouseRepository.Entities.Where(item => warehouseIds.Contains(item.Id)),
                cancellationToken);
            if (warehouses.Count != warehouseIds.Length)
            {
                await unitOfWork.RollBackTransaction(cancellationToken);
                return Result<GoodsReceiptSummary>.Error("یک یا چند انبار انتخاب‌شده پیدا نشد.");
            }
            var warehousesById = warehouses.ToDictionary(item => item.Id);

            var preparedItems = new List<PreparedItem>(request.Items.Count);
            // Track suppliers and invoices created during this transaction, before SaveAsync persists them.
            var supplierCache = new Dictionary<string, Supplier>(StringComparer.Ordinal);
            var invoiceCache = new Dictionary<string, Invoice>(StringComparer.Ordinal);
            var receiptDate = Invoice.GetReceiptDate(existing is not null && !updateInitial
                ? existing.EnteredAtUtc : request.EnteredAtUtc);
            var regroupInvoices = existing is not null && updateInitial &&
                Invoice.GetReceiptDate(existing.EnteredAtUtc) != receiptDate;
            var itemIndex = 0;
            foreach (var pair in resolvedItems.Data!.Zip(request.Items))
            {
                var source = pair.Second;
                var oldItem = matchedItems[itemIndex++];
                Invoice? invoice = null;
                Supplier? supplier = null;
                if (updateInvoice && source.InvoiceStatus != Domain.Enums.InvoiceStatus.HasInvoice)
                {
                    var resolvedSupplier = await ResolveSupplierAsync(
                        source.SupplierId, source.SupplierTitle, supplierCache, cancellationToken);
                    if (resolvedSupplier.Error is not null)
                    {
                        await unitOfWork.RollBackTransaction(cancellationToken);
                        return Result<GoodsReceiptSummary>.Error(resolvedSupplier.Error);
                    }
                    supplier = resolvedSupplier.Supplier;
                }
                if ((updateInvoice || regroupInvoices) &&
                    source.InvoiceStatus == Domain.Enums.InvoiceStatus.HasInvoice)
                {
                    var invoiceNumber = Invoice.NormalizeNumber(source.InvoiceNumber!);
                    var oldInvoice = oldItem?.InvoiceId is Guid oldInvoiceId
                        ? await unitOfWork.Repository<Invoice>().GetByIdAsync(oldInvoiceId, cancellationToken) : null;
                    // Only locked, unchanged rows bypass resolution. Editable rows must
                    // resolve against the actual invoice day, including legacy links.
                    var resolvedInvoice = oldInvoice is { IsLocked: true } && oldInvoice.InvoiceNumber == invoiceNumber &&
                        oldInvoice.SupplierId == source.SupplierId && string.IsNullOrWhiteSpace(source.SupplierTitle) &&
                        Invoice.GetReceiptDate(existing!.EnteredAtUtc) == Invoice.GetReceiptDate(request.EnteredAtUtc)
                        ? (Invoice: oldInvoice, Error: (string?)null)
                        : await ResolveInvoiceAsync(
                        invoiceNumber,
                        source.SupplierId,
                        source.SupplierTitle,
                        receiptDate,
                        supplierCache,
                        invoiceCache,
                        cancellationToken);
                    if (resolvedInvoice.Error is not null)
                    {
                        await unitOfWork.RollBackTransaction(cancellationToken);
                        return Result<GoodsReceiptSummary>.Error(resolvedInvoice.Error);
                    }

                    invoice = resolvedInvoice.Invoice!;
                    if (invoice.IsLocked && oldItem?.InvoiceId != invoice.Id)
                    {
                        await unitOfWork.RollBackTransaction(cancellationToken);
                        return Result<GoodsReceiptSummary>.Error(Invoice.LockedMessage);
                    }
                }
                preparedItems.Add(new PreparedItem(
                    pair.First,
                    source.WarehouseId is Guid warehouseId ? warehousesById[warehouseId] : null,
                    source.InvoiceStatus,
                    invoice,
                    source.ReceiptNumber,
                    supplier));
            }

            var receipt = existing ?? new GoodsReceipt(
                request.EnteredAtUtc,
                request.Description,
                deliverer!.Id,
                request.PageNumber);

            if (existing is not null && updateInitial)
                receipt.UpdateInitialEntry(request.EnteredAtUtc, request.Description,
                    deliverer!.Id, request.PageNumber);

            var matchedOldItemIds = new HashSet<Guid>();

            var issueNumbers = request.Items
                .Select(item => item.IssueNumber?.Trim())
                .Where(number => !string.IsNullOrEmpty(number))
                .Distinct()
                .ToArray();
            var issueRepository = unitOfWork.Repository<GoodsIssueItem>();
            var issueCandidates = await issueRepository.ToListAsync(
                issueRepository.Entities.Where(item => issueNumbers.Contains(item.GoodsIssue.IssueNumber)),
                cancellationToken);
            var issueHeaders = await unitOfWork.Repository<GoodsIssue>().ToListAsync(
                unitOfWork.Repository<GoodsIssue>().Entities.Where(issue => issueNumbers.Contains(issue.IssueNumber)),
                cancellationToken);
            var issueNumberById = issueHeaders.ToDictionary(issue => issue.Id, issue => issue.IssueNumber);
            var linkedIssues = new List<GoodsIssueItem?>();
            foreach (var pair in preparedItems.Zip(request.Items))
            {
                var oldItem = matchedItems[linkedIssues.Count];
                if (!updateInitial || oldItem?.Invoice?.IsLocked == true)
                {
                    linkedIssues.Add(oldItem?.GoodsIssueItemId is Guid oldIssueId
                        ? await issueRepository.GetByIdAsync(oldIssueId, cancellationToken) : null);
                    continue;
                }
                var number = pair.Second.IssueNumber?.Trim();
                if (string.IsNullOrEmpty(number))
                {
                    linkedIssues.Add(null);
                    continue;
                }

                var matches = issueCandidates.Where(item =>
                    item.IsReturnable &&
                    issueNumberById[item.GoodsIssueId] == number &&
                    (item.ProductId == pair.First.Product.ProductId ||
                     (item.ProductId == null && item.ProductCode == pair.First.Product.ProductCode))).ToArray();
                var selectedId = pair.Second.GoodsIssueItemId;
                // Older clients may omit the selection when editing an existing link.
                if (!selectedId.HasValue && matches.Any(item => item.Id == oldItem?.GoodsIssueItemId))
                    selectedId = oldItem!.GoodsIssueItemId;
                var selected = selectedId.HasValue
                    ? matches.SingleOrDefault(item => item.Id == selectedId.Value)
                    : matches.Length == 1 ? matches[0] : null;
                if (selected is null)
                {
                    await unitOfWork.RollBackTransaction(cancellationToken);
                    return Result<GoodsReceiptSummary>.Error(matches.Length == 0
                        ? $"برای شماره سند خروجی «{number}» ردیف دارای تیک برگشت دارد از کالای «{pair.First.Product.ProductTitle}» پیدا نشد."
                        : $"ردیف برگشت کالای «{pair.First.Product.ProductTitle}» در سند خروجی «{number}» را انتخاب کنید؛ انتخاب قبلی ممکن است دیگر معتبر نباشد.");
                }
                linkedIssues.Add(await issueRepository.GetByIdAsync(selected.Id, cancellationToken));
            }

            var affectedIssueIds = linkedIssues.Where(item => item is not null)
                .Select(item => item!.Id)
                .Concat(oldItems.Where(item => item.GoodsIssueItemId.HasValue)
                    .Select(item => item.GoodsIssueItemId!.Value))
                .Distinct().ToArray();
            var otherReturns = await itemRepository.ToListAsync(itemRepository.Entities
                .Where(item => item.GoodsIssueItemId.HasValue &&
                    affectedIssueIds.Contains(item.GoodsIssueItemId.Value) &&
                    item.GoodsReceiptId != receipt.Id)
                .Select(item => new { item.GoodsIssueItemId, item.Quantity, item.GoodsReceipt.EnteredAtUtc }),
                cancellationToken);
            foreach (var issue in linkedIssues.Where(item => item is not null).Select(item => item!).DistinctBy(item => item.Id))
            {
                var total = otherReturns.Where(item => item.GoodsIssueItemId == issue.Id).Sum(item => item.Quantity) +
                    linkedIssues.Select((item, index) => (item, index))
                        .Where(pair => pair.item?.Id == issue.Id)
                        .Sum(pair => preparedItems[pair.index].Product.Quantity);
                if (total > issue.Quantity)
                {
                    await unitOfWork.RollBackTransaction(cancellationToken);
                    return Result<GoodsReceiptSummary>.Error(
                        $"عدم تطبیق تعداد/مقدار کالای ورودی و خروجی: مجموع عودت‌های کالای «{issue.ProductCode}» ({total}) از مقدار خروج ({issue.Quantity}) بیشتر است.");
                }
            }

            var inventoryItems = new List<GoodsReceiptItem>();
            for (var sortOrder = 0; sortOrder < preparedItems.Count; sortOrder++)
            {
                var item = preparedItems[sortOrder];
                var old = matchedItems[sortOrder];
                if (old is not null && old.ProductId != item.Product.ProductId)
                    old = null;
                if (old is not null)
                {
                    matchedOldItemIds.Add(old.Id);
                }
                if (old is null)
                {
                    if (!updateInitial && existing is not null) continue;
                    receipt.AddItem(
                        item.Product.ProductId, item.Warehouse?.Id, item.InvoiceStatus,
                        item.Invoice, item.ReceiptNumber,
                        item.Product.Quantity, item.Product.RequestNumber, item.Product.Description,
                        sortOrder);
                    receipt.Items.Last().SetGoodsIssueItem(linkedIssues[sortOrder]);
                    receipt.Items.Last().SetSupplier(item.Supplier);
                    inventoryItems.Add(receipt.Items.Last());
                    if (existing is not null)
                        await itemRepository.AddAsync(receipt.Items.Last(), cancellationToken);
                    continue;
                }

                var oldInvoice = old.InvoiceId is Guid invoiceId
                    ? await unitOfWork.Repository<Invoice>().GetByIdAsync(invoiceId, cancellationToken) : null;
                if (oldInvoice?.IsLocked == true) { inventoryItems.Add(old); continue; }
                var tracked = await itemRepository.GetByIdAsync(old.Id, cancellationToken);
                tracked!.Update(
                    updateWarehouse ? item.Warehouse?.Id : old.WarehouseId,
                    updateInvoice ? item.InvoiceStatus : old.InvoiceStatus,
                    updateInvoice || regroupInvoices ? item.Invoice?.Id : old.InvoiceId,
                    updateInvoice || regroupInvoices ? item.Invoice : old.Invoice,
                    updateReceipt ? item.ReceiptNumber : old.ReceiptNumber,
                    updateInitial ? item.Product.Quantity : old.Quantity,
                    updateInitial ? item.Product.RequestNumber : old.RequestNumber,
                    updateInitial ? item.Product.Description : old.Description,
                    updateInitial ? sortOrder : old.SortOrder);
                inventoryItems.Add(tracked);
                if (updateInvoice)
                    tracked.SetSupplier(item.Supplier);
                if (updateInitial)
                    tracked.SetGoodsIssueItem(linkedIssues[sortOrder]);
            }

            if (existing is not null && updateInitial)
            {
                foreach (var old in oldItems.Where(item => !matchedOldItemIds.Contains(item.Id)))
                {
                    var tracked = await itemRepository.GetByIdAsync(old.Id, cancellationToken);
                    await itemRepository.DeleteAsync(tracked!, cancellationToken);
                }
            }

            if (updateInitial)
            {
                foreach (var issueId in affectedIssueIds)
                {
                    var issue = await issueRepository.GetByIdAsync(issueId, cancellationToken);
                    var dates = otherReturns.Where(item => item.GoodsIssueItemId == issueId)
                        .Select(item => item.EnteredAtUtc)
                        .Concat(linkedIssues.Any(item => item?.Id == issueId)
                            ? [request.EnteredAtUtc] : []);
                    var returnAtUtc = dates.Any() ? dates.Max() : (DateTimeOffset?)null;
                    if (issue!.ReturnAtUtc != returnAtUtc &&
                        !await GoodsIssues.GoodsIssueEditGuard.CanChangeItemAsync(unitOfWork, issue, cancellationToken))
                    {
                        await unitOfWork.RollBackTransaction(cancellationToken);
                        return Result<GoodsReceiptSummary>.Error(Common.Concurrency.ConcurrencyMessages.Conflict);
                    }
                    issue.SetReturnAtUtc(returnAtUtc);
                }
            }

            if (existing is null)
                await receiptRepository.AddAsync(receipt, cancellationToken);
            var inventoryResult = await inventory.SynchronizeGoodsReceiptAsync(receipt.Id, inventoryItems, cancellationToken);
            if (!inventoryResult.IsSuccess)
            {
                await unitOfWork.RollBackTransaction(CancellationToken.None);
                return Result<GoodsReceiptSummary>.Error(inventoryResult.Messages);
            }
            await unitOfWork.SaveAsync(cancellationToken);
            await Invoices.ReceiptInvoiceResolver.RemoveUnusedShellsAsync(unitOfWork, previousInvoiceIds, cancellationToken);
            await unitOfWork.CommitTransaction(cancellationToken);

            var summaries = await receiptRepository.ToListAsync(
                receiptRepository.Entities.Where(item => item.Id == receipt.Id).ToSummary(),
                cancellationToken);
            return Result<GoodsReceiptSummary>.Success(summaries[0]);
        }
        catch
        {
            await unitOfWork.RollBackTransaction(cancellationToken);
            throw;
        }
    }

    private async Task<(Person? Deliverer, string? Error)> ResolveDelivererAsync(
        Guid? delivererId,
        string? delivererFullName,
        CancellationToken cancellationToken)
    {
        var repository = unitOfWork.Repository<Person>();
        if (delivererId.HasValue)
        {
            var deliverer = await repository.GetByIdAsync(delivererId.Value, cancellationToken);
            return deliverer is null
                ? (null, "تحویل‌دهنده انتخاب‌شده پیدا نشد.")
                : (deliverer, null);
        }

        if (string.IsNullOrWhiteSpace(delivererFullName))
        {
            return (null, "نام تحویل‌دهنده وارد نشده است.");
        }

        var normalizedFullName = TextComparison.CreateCompactKey(delivererFullName);
        var matches = await repository.ToListAsync(
            repository.Entities
                .Where(person => person.NormalizedFullName == normalizedFullName)
                .OrderBy(person => person.Id)
                .Take(1),
            cancellationToken);
        if (matches.Count > 0)
        {
            return (matches[0], null);
        }

        var newDeliverer = new Person(delivererFullName, string.Empty);
        await repository.AddAsync(newDeliverer, cancellationToken);
        return (newDeliverer, null);
    }

    private async Task<(Supplier? Supplier, string? Error)> ResolveSupplierAsync(
        Guid? supplierId,
        string? supplierTitle,
        IDictionary<string, Supplier> supplierCache,
        CancellationToken cancellationToken)
    {
        var repository = unitOfWork.Repository<Supplier>();
        if (supplierId.HasValue)
        {
            var supplier = await repository.GetByIdAsync(supplierId.Value, cancellationToken);
            if (supplier is null)
                return (null, "تأمین‌کننده انتخاب‌شده پیدا نشد.");

            // Reuse the same supplier if another row specifies it by title.
            supplierCache.TryAdd(NormalizeSupplierTitle(supplier.Title), supplier);
            return (supplier, null);
        }

        if (string.IsNullOrWhiteSpace(supplierTitle))
        {
            return (null, null);
        }

        var normalizedTitle = NormalizeSupplierTitle(supplierTitle);
        if (supplierCache.TryGetValue(normalizedTitle, out var cachedSupplier))
            return (cachedSupplier, null);

        var suppliers = await repository.GetAllAsync(cancellationToken);
        var existingSupplier = suppliers.FirstOrDefault(
            supplier => NormalizeSupplierTitle(supplier.Title) == normalizedTitle);
        if (existingSupplier is not null)
        {
            supplierCache[normalizedTitle] = existingSupplier;
            return (existingSupplier, null);
        }

        var newSupplier = new Supplier(supplierTitle.Trim(), null);
        await repository.AddAsync(newSupplier, cancellationToken);
        supplierCache[normalizedTitle] = newSupplier;
        return (newSupplier, null);
    }

    private async Task<(Invoice? Invoice, string? Error)> ResolveInvoiceAsync(
        string invoiceNumber,
        Guid? supplierId,
        string? supplierTitle,
        DateOnly receiptDate,
        IDictionary<string, Supplier> supplierCache,
        IDictionary<string, Invoice> invoiceCache,
        CancellationToken cancellationToken)
    {
        var resolvedSupplier = await ResolveSupplierAsync(
            supplierId,
            supplierTitle,
            supplierCache,
            cancellationToken);
        if (resolvedSupplier.Error is not null)
        {
            return (null, resolvedSupplier.Error);
        }

        var resolvedSupplierId = resolvedSupplier.Supplier?.Id;
        return await Invoices.ReceiptInvoiceResolver.ResolveAsync(unitOfWork, invoiceNumber,
            resolvedSupplierId, receiptDate, invoiceCache, cancellationToken);
    }

    private static string NormalizeSupplierTitle(string value) =>
        string.Join(
                ' ',
                value.Replace('‌', ' ')
                    .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToUpperInvariant();

    private async Task<Result<IReadOnlyCollection<ResolvedItem>>> ResolveProductsAsync(
        IReadOnlyCollection<CreateGoodsReceiptItem> items,
        CancellationToken cancellationToken)
    {
        var productRepository = unitOfWork.Repository<Product>();
        var existingIds = items
            .Where(item => item.ProductId.HasValue)
            .Select(item => item.ProductId!.Value)
            .Distinct()
            .ToArray();

        var existingProducts = await productRepository.ToListAsync(
            productRepository.Entities
                .Where(product => existingIds.Contains(product.Id))
                .Select(product => new ProductLookup(
                    product.Id,
                    product.Title,
                    product.Code,
                    product.UnitOfMeasureId,
                    product.UnitOfMeasure.Title)),
            cancellationToken);
        if (existingProducts.Count != existingIds.Length)
        {
            return Result<IReadOnlyCollection<ResolvedItem>>.Error(
                "یک یا چند کالای انتخاب‌شده پیدا نشد.");
        }

        var newItems = items.Where(item => !item.ProductId.HasValue).ToArray();
        var newTitleKeys = newItems
            .Select(item => Product.CreateComparisonKey(item.ProductTitle!))
            .ToArray();
        var newCodeKeys = newItems
            .Select(item => Product.CreateComparisonKey(item.ProductCode!))
            .ToArray();
        if (newItems.Length > 0)
        {
            var duplicateProducts = await productRepository.ToListAsync(
                productRepository.Entities
                    .Where(product =>
                        newTitleKeys.Contains(product.NormalizedTitle) ||
                        newCodeKeys.Contains(product.NormalizedCode))
                    .Select(product => new
                    {
                        product.Title,
                        product.Code,
                        product.NormalizedTitle,
                        product.NormalizedCode
                    }),
                cancellationToken);
            var duplicateTitle = duplicateProducts.FirstOrDefault(
                product => newTitleKeys.Contains(product.NormalizedTitle));
            if (duplicateTitle is not null)
            {
                return Result<IReadOnlyCollection<ResolvedItem>>.Error(
                    $"عنوان کالا «{duplicateTitle.Title}» قبلاً ثبت شده است؛ کالا را از فهرست انتخاب کنید.");
            }

            var duplicateCode = duplicateProducts.FirstOrDefault(
                product => newCodeKeys.Contains(product.NormalizedCode));

            if (duplicateCode is not null && duplicateCode.Code != "-")
            {
                return Result<IReadOnlyCollection<ResolvedItem>>.Error(
                    $"کد کالا «{duplicateCode.Code}» قبلاً ثبت شده است؛ کالا را از فهرست انتخاب کنید.");
            }
        }

        var unitRepository = unitOfWork.Repository<UnitOfMeasure>();
        var requestedUnitIds = newItems
            .Select(item => item.UnitOfMeasureId!.Value)
            .Distinct()
            .ToArray();
        var storedUnits = await unitRepository.ToListAsync(
            unitRepository.Entities.Where(unit => requestedUnitIds.Contains(unit.Id)),
            cancellationToken);
        if (storedUnits.Count != requestedUnitIds.Length)
        {
            return Result<IReadOnlyCollection<ResolvedItem>>.Error(
                "واحد اندازه‌گیری انتخاب‌شده پیدا نشد.");
        }
        var unitsById = storedUnits.ToDictionary(unit => unit.Id);

        var existingById = existingProducts.ToDictionary(product => product.Id);
        var createdProducts = new Dictionary<string, (Product Product, string UnitTitle)>(
            StringComparer.Ordinal);
        var result = new List<ResolvedItem>(items.Count);
        foreach (var item in items)
        {
            if (item.ProductId.HasValue)
            {
                var product = existingById[item.ProductId.Value];
                result.Add(new ResolvedItem(
                    product.Id,
                    product.Title,
                    product.Code,
                    product.UnitTitle,
                    item.Quantity,
                    item.RequestNumber,
                    item.Description));
                continue;
            }

            var unit = unitsById[item.UnitOfMeasureId!.Value];
            var codeKey = Product.CreateComparisonKey(item.ProductCode!);
            var productKey = Product.IsPlaceholderCode(item.ProductCode!)
                ? $"{codeKey}:{Product.CreateComparisonKey(item.ProductTitle!)}:{unit.Id}"
                : codeKey;
            if (!createdProducts.TryGetValue(productKey, out var created))
            {
                var product = new Product(
                    item.ProductTitle!,
                    item.ProductCode!,
                    unit.Id,
                    null);
                await productRepository.AddAsync(product, cancellationToken);
                created = (product, unit.Title);
                createdProducts[productKey] = created;
            }
            result.Add(new ResolvedItem(
                created.Product.Id,
                created.Product.Title,
                created.Product.Code,
                created.UnitTitle,
                item.Quantity,
                item.RequestNumber,
                item.Description));
        }

        return Result<IReadOnlyCollection<ResolvedItem>>.Success(result);
    }

    private sealed record ProductLookup(
        Guid Id,
        string Title,
        string Code,
        Guid UnitOfMeasureId,
        string UnitTitle);

    private sealed record ResolvedItem(
        Guid ProductId,
        string ProductTitle,
        string ProductCode,
        string UnitTitle,
        decimal Quantity,
        string? RequestNumber,
        string? Description);

    private sealed record PreparedItem(
        ResolvedItem Product,
        StorageWarehouse? Warehouse,
        Domain.Enums.InvoiceStatus? InvoiceStatus,
        Invoice? Invoice,
        string? ReceiptNumber,
        Supplier? Supplier);
}
