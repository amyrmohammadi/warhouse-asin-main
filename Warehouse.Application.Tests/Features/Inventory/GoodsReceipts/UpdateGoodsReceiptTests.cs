using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Concurrency;
using Warehouse.Application.Features.Inventory.GoodsReceipts.Commands.CreateGoodsReceipt;
using Warehouse.Application.Features.Inventory.GoodsReceipts.Commands.UpdateGoodsReceipt;
using Warehouse.Domain.Common;
using Warehouse.Domain.Entities;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Tests.Features.Inventory.GoodsReceipts;

public sealed class UpdateGoodsReceiptTests
{
    [Theory]
    [InlineData(true, 1, false, false)]
    [InlineData(false, 1, false, false)]
    [InlineData(true, 0, true, false)]
    [InlineData(true, 0, false, true)]
    public async Task Update_RegroupsInvoiceByActualReceiptDay_AndReusesExistingIdentity(
        bool canEditInvoice, int dayDifference, bool legacyDay, bool incorrectInvoiceDay)
    {
        await using var context = new ApplicationTestContext();
        var day = new DateTimeOffset(2026, 10, 19, 8, 0, 0, TimeSpan.Zero);
        var warehouse = new StorageWarehouse("انبار", null);
        var person = new Person("تحویل‌دهنده", "");
        var unit = new UnitOfMeasure("عدد", null);
        var product = new Product("کالا", "001", unit.Id, null);
        var supplier = new Supplier("طرف حساب", null);
        var oldInvoice = new Invoice("INV-1", supplier.Id,
            legacyDay ? null : Invoice.GetReceiptDate(day).AddDays(incorrectInvoiceDay ? -1 : 0));
        var target = legacyDay ? oldInvoice : new Invoice("INV-1", supplier.Id, Invoice.GetReceiptDate(day.AddDays(dayDifference)));
        var invoiceData = new List<Invoice> { oldInvoice };
        if (target != oldInvoice) invoiceData.Add(target);
        foreach (var invoice in invoiceData)
            typeof(Invoice).GetProperty(nameof(Invoice.Supplier))!.SetValue(invoice, supplier);
        typeof(Product).GetProperty(nameof(Product.UnitOfMeasure))!.SetValue(product, unit);
        var receipt = new GoodsReceipt(day, null, person.Id, "1");
        typeof(GoodsReceipt).GetProperty(nameof(GoodsReceipt.Deliverer))!.SetValue(receipt, person);
        receipt.AddItem(product.Id, warehouse.Id, InvoiceStatus.HasInvoice, oldInvoice, null, 1, null, null, 0);
        var item = receipt.Items.Single();
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Product))!.SetValue(item, product);
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Warehouse))!.SetValue(item, warehouse);
        Register(context, new MemoryRepository<StorageWarehouse>([warehouse]));
        Register(context, new MemoryRepository<Person>([person]));
        Register(context, new MemoryRepository<Product>([product]));
        Register(context, new MemoryRepository<UnitOfMeasure>([unit]));
        Register(context, new MemoryRepository<Supplier>([supplier]));
        Register(context, new MemoryRepository<Invoice>(invoiceData));
        Register(context, new MemoryRepository<GoodsReceipt>([receipt]));
        Register(context, new MemoryRepository<GoodsReceiptItem>([item]));

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var values = new CreateGoodsReceiptCommand(day.AddDays(dayDifference), null, person.Id, null, "1",
                [new CreateGoodsReceiptItem(product.Id, null, null, null, warehouse.Id, InvoiceStatus.HasInvoice,
                    "INV-1", supplier.Id, null, null, 1, null, null, Id: item.Id)]);
            var result = await context.Sender.Send(new UpdateGoodsReceiptCommand(receipt.Id, values,
                true, canEditInvoice, true, receipt.ConcurrencyStamp));
            Assert.True(result.IsSuccess, string.Join("; ", result.Messages));
            Assert.Equal(target.Id, item.InvoiceId);
            Assert.Equal(Invoice.GetReceiptDate(receipt.EnteredAtUtc), item.Invoice!.ReceiptDate);
            Assert.Single(invoiceData);
        }
    }

    [Fact]
    public async Task ChangingLinkedReceiptProduct_IsRejectedEvenWhenTheIssueNumberIsClearedInTheSameSave()
    {
        await using var context = new ApplicationTestContext();
        var receipt = new GoodsReceipt(DateTimeOffset.UtcNow, null, Guid.NewGuid(), "1");
        receipt.AddItem(Guid.NewGuid(), Guid.NewGuid(), null, null, "REC-1", 1, null, null, 0);
        var item = receipt.Items.Single();
        var originalProduct = item.ProductId;
        var issue = new GoodsIssue("OUT-1", DateTimeOffset.UtcNow, null, Guid.NewGuid());
        var issueItem = issue.AddItem(originalProduct, "P-1", 1, null, null, null, null, null, null, 0);
        item.SetGoodsIssueItem(issueItem);
        Register(context, new MemoryRepository<GoodsReceipt>([receipt]));
        Register(context, new MemoryRepository<GoodsReceiptItem>([item]));
        Register(context, new MemoryRepository<Invoice>([]));
        var values = new CreateGoodsReceiptCommand(receipt.EnteredAtUtc, null, receipt.DelivererId, null, "1",
            [new CreateGoodsReceiptItem(Guid.NewGuid(), null, null, null, item.WarehouseId, null, null,
                null, null, "REC-1", 1, null, null, IssueNumber: null, Id: item.Id)]);
        var result = await context.Sender.Send(new UpdateGoodsReceiptCommand(receipt.Id, values,
            true, true, true, receipt.ConcurrencyStamp));
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Messages, message => message.Contains("ابتدا ارتباط شماره خروج"));
        Assert.Equal(originalProduct, item.ProductId);
        Assert.Equal(issueItem.Id, item.GoodsIssueItemId);
        await context.UnitOfWork.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(InvoiceStatus.DoesNotHave)]
    [InlineData(InvoiceStatus.HasInvoice)]
    public async Task Update_StoresCounterpartyOnItemOnlyWithoutInvoice(InvoiceStatus? status)
    {
        await using var context = new ApplicationTestContext();
        var warehouse = new StorageWarehouse("انبار", null);
        var person = new Person("تحویل‌دهنده", "");
        var unit = new UnitOfMeasure("عدد", null);
        var product = new Product("کالا", "P-1", unit.Id, null);
        var supplier = new Supplier("طرف حساب", null);
        typeof(Product).GetProperty(nameof(Product.UnitOfMeasure))!.SetValue(product, unit);
        var receipt = new GoodsReceipt(DateTimeOffset.UtcNow, null, person.Id, "1");
        typeof(GoodsReceipt).GetProperty(nameof(GoodsReceipt.Deliverer))!.SetValue(receipt, person);
        receipt.AddItem(product.Id, warehouse.Id, null, null, null, 1, null, null, 0);
        var item = receipt.Items.Single();
        item.SetSupplier(new Supplier("طرف حساب قبلی", null));
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Product))!.SetValue(item, product);
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Warehouse))!.SetValue(item, warehouse);
        var invoice = new Invoice("INV-1", supplier.Id, Invoice.GetReceiptDate(receipt.EnteredAtUtc));
        typeof(Invoice).GetProperty(nameof(Invoice.Supplier))!.SetValue(invoice, supplier);
        Register(context, new MemoryRepository<StorageWarehouse>([warehouse]));
        Register(context, new MemoryRepository<Person>([person]));
        Register(context, new MemoryRepository<Product>([product]));
        Register(context, new MemoryRepository<UnitOfMeasure>([unit]));
        Register(context, new MemoryRepository<Supplier>([supplier]));
        Register(context, new MemoryRepository<Invoice>([invoice]));
        Register(context, new MemoryRepository<GoodsReceipt>([receipt]));
        Register(context, new MemoryRepository<GoodsReceiptItem>([item]));
        var values = new CreateGoodsReceiptCommand(receipt.EnteredAtUtc, null, person.Id, null, "1",
            [new CreateGoodsReceiptItem(product.Id, null, null, null, warehouse.Id, status,
                status == InvoiceStatus.HasInvoice ? "INV-1" : null, supplier.Id, null, null, 1, null, null)]);

        var result = await context.Sender.Send(new UpdateGoodsReceiptCommand(
            receipt.Id, values, false, true, false, receipt.ConcurrencyStamp));

        Assert.True(result.IsSuccess);
        Assert.Equal(status == InvoiceStatus.HasInvoice ? null : supplier.Id, item.SupplierId);
        Assert.Equal(status == InvoiceStatus.HasInvoice ? invoice.Id : null, item.InvoiceId);
        Assert.Equal(supplier.Id, result.Data!.Items.Single().SupplierId);
        Assert.Equal(supplier.Title, result.Data.Items.Single().Counterparty);
    }

    [Fact]
    public async Task Create_WithDuplicatePageNumber_IsRejectedWithMergeGuidance()
    {
        await using var context = new ApplicationTestContext();
        var existing = new GoodsReceipt(
            DateTimeOffset.UtcNow,
            null,
            Guid.NewGuid(),
            "12");
        Register(context, new MemoryRepository<GoodsReceipt>([existing]));
        var command = new CreateGoodsReceiptCommand(
            DateTimeOffset.UtcNow,
            null,
            Guid.NewGuid(),
            null,
            " 12 ",
            [new CreateGoodsReceiptItem(
                Guid.NewGuid(), null, null, null, Guid.NewGuid(),
                InvoiceStatus.DoesNotHave, null, null, null, null,
                1, null, null)]);

        var result = await context.Sender.Send(command);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Messages, message =>
            message.Contains("شماره صفحه «12» قبلاً ثبت شده است") &&
            message.Contains("همان شماره صفحه را در فهرست ورودی کالا پیدا کنید"));
        await context.UnitOfWork.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
        await context.UnitOfWork.Received(1).RollBackTransaction(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true, 0, false)]
    [InlineData(false, 1, true)]
    [InlineData(false, 0, true)]
    [InlineData(false, -10, true)]
    [InlineData(false, 0, false, true)]
    public async Task UpdateInvoice_MatchesNumberSupplierAndOpenStatus_RegardlessOfReceiptDay(
        bool differentSupplier, int dayDifference, bool reuseInvoice, bool locked = false)
    {
        await using var context = new ApplicationTestContext();
        var warehouse = new StorageWarehouse("انبار", null);
        var person = new Person("تحویل دهنده", "");
        var unit = new UnitOfMeasure("عدد", null);
        var product = new Product("کالا", "001", unit.Id, null);
        var firstSupplier = new Supplier("تأمین‌کننده اول", null);
        var secondSupplier = new Supplier("تأمین‌کننده دوم", null);
        var oldInvoice = new Invoice("OLD-INVOICE", firstSupplier.Id);
        var enteredAt = new DateTimeOffset(2026, 10, 20, 10, 0, 0, TimeSpan.Zero);
        var selectedSupplier = differentSupplier ? secondSupplier : firstSupplier;
        var selectedInvoice = new Invoice("EXISTING-INVOICE", selectedSupplier.Id,
            Invoice.GetReceiptDate(enteredAt).AddDays(dayDifference));
        if (locked) selectedInvoice.UpdateDetails(null, null, InvoiceProcessingStatus.SentToFinance);
        typeof(Product).GetProperty(nameof(Product.UnitOfMeasure))!.SetValue(product, unit);
        typeof(Invoice).GetProperty(nameof(Invoice.Supplier))!.SetValue(oldInvoice, firstSupplier);
        typeof(Invoice).GetProperty(nameof(Invoice.Supplier))!.SetValue(selectedInvoice, selectedSupplier);

        var receipt = new GoodsReceipt(enteredAt, null, person.Id, "1");
        typeof(GoodsReceipt).GetProperty(nameof(GoodsReceipt.Deliverer))!.SetValue(receipt, person);
        receipt.AddItem(product.Id, warehouse.Id, InvoiceStatus.HasInvoice, oldInvoice,
            "OLD-RECEIPT", 1, null, null, 0);
        var item = receipt.Items.Single();
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Product))!.SetValue(item, product);
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Warehouse))!.SetValue(item, warehouse);

        Register(context, new MemoryRepository<StorageWarehouse>([warehouse]));
        Register(context, new MemoryRepository<Person>([person]));
        Register(context, new MemoryRepository<Product>([product]));
        Register(context, new MemoryRepository<UnitOfMeasure>([unit]));
        Register(context, new MemoryRepository<Supplier>([firstSupplier, secondSupplier]));
        var invoices = new MemoryRepository<Invoice>([oldInvoice, selectedInvoice]);
        Register(context, invoices);
        Register(context, new MemoryRepository<GoodsReceipt>([receipt]));
        Register(context, new MemoryRepository<GoodsReceiptItem>([item]));

        var values = new CreateGoodsReceiptCommand(
            receipt.EnteredAtUtc, null, person.Id, null, "1",
            [new CreateGoodsReceiptItem(
                product.Id, null, null, null, warehouse.Id, InvoiceStatus.HasInvoice,
                "EXISTING-INVOICE", firstSupplier.Id, null, "NEW-RECEIPT",
                1, null, null)]);

        var result = await context.Sender.Send(
            new UpdateGoodsReceiptCommand(
                receipt.Id, values, true, true, true, receipt.ConcurrencyStamp));

        Assert.True(result.IsSuccess);
        Assert.Equal(reuseInvoice, selectedInvoice.Id == item.InvoiceId);
        Assert.False(item.Invoice!.IsLocked);
        Assert.Equal("EXISTING-INVOICE", item.Invoice?.InvoiceNumber);
        Assert.Equal(firstSupplier.Id, item.Invoice?.SupplierId);
        Assert.Equal("OLD-INVOICE", oldInvoice.InvoiceNumber);
        Assert.Equal(firstSupplier.Id, oldInvoice.SupplierId);
        Assert.Equal(selectedSupplier.Id, selectedInvoice.SupplierId);
        Assert.Equal(reuseInvoice ? selectedInvoice.ReceiptDate : null, item.Invoice?.ReceiptDate);
        Assert.Equal(reuseInvoice ? 2 : 3, invoices.Entities.Count());
    }

    [Theory]
    [InlineData(true, false, false, InvoiceStatus.HasInvoice, false)]
    [InlineData(false, true, false, InvoiceStatus.HasInvoice, false)]
    [InlineData(false, false, true, InvoiceStatus.HasInvoice, false)]
    [InlineData(true, true, true, InvoiceStatus.HasInvoice, false)]
    [InlineData(false, true, true, null, false)]
    [InlineData(true, false, true, null, false)]
    [InlineData(false, false, false, InvoiceStatus.HasInvoice, true)]
    [InlineData(true, false, false, InvoiceStatus.HasInvoice, true)]
    public async Task Update_OnlyChangesAuthorizedSections_AndPreservesIds(
        bool initial, bool invoice, bool receiptPermission, InvoiceStatus? status, bool warehousePermission)
    {
        await using var context = new ApplicationTestContext();
        var warehouse = new StorageWarehouse("انبار", null);
        var requestedWarehouse = new StorageWarehouse("انبار جدید", null);
        var person = new Person("تحویل دهنده", "");
        var unit = new UnitOfMeasure("عدد", null);
        var product = new Product("کالا", "001", unit.Id, null);
        var oldInvoice = new Invoice("OLD-INVOICE", null);
        typeof(Product).GetProperty(nameof(Product.UnitOfMeasure))!.SetValue(product, unit);

        var receipt = new GoodsReceipt(DateTimeOffset.UtcNow, "old", person.Id, "1");
        typeof(GoodsReceipt).GetProperty(nameof(GoodsReceipt.Deliverer))!.SetValue(receipt, person);
        receipt.AddItem(product.Id, warehouse.Id, InvoiceStatus.HasInvoice, oldInvoice,
            "OLD-RECEIPT", 2, "old-request", "old-description", 0);
        var item = receipt.Items.Single();
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Product))!.SetValue(item, product);
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Warehouse))!.SetValue(item, warehouse);
        var itemId = item.Id;

        Register(context, new MemoryRepository<StorageWarehouse>([warehouse, requestedWarehouse]));
        Register(context, new MemoryRepository<Person>([person]));
        Register(context, new MemoryRepository<Product>([product]));
        Register(context, new MemoryRepository<UnitOfMeasure>([unit]));
        Register(context, new MemoryRepository<Supplier>([]));
        Register(context, new MemoryRepository<Invoice>([oldInvoice]));
        Register(context, new MemoryRepository<GoodsReceipt>([receipt]));
        Register(context, new MemoryRepository<GoodsReceiptItem>([item]));

        var values = new CreateGoodsReceiptCommand(
            receipt.EnteredAtUtc.AddDays(1), "new", person.Id, null, "2",
            [new CreateGoodsReceiptItem(
                product.Id, null, null, null, requestedWarehouse.Id, status,
                status.HasValue ? "NEW-INVOICE" : null, null, null, "NEW-RECEIPT",
                7, "new-request", "new-description")]);
        var originalStamp = receipt.ConcurrencyStamp;

        var result = await context.Sender.Send(
            new UpdateGoodsReceiptCommand(
                receipt.Id, values, initial, invoice, receiptPermission, originalStamp, warehousePermission));

        Assert.True(result.IsSuccess);
        Assert.NotEqual(originalStamp, receipt.ConcurrencyStamp);
        Assert.Equal(receipt.ConcurrencyStamp, result.Data!.ConcurrencyStamp);
        Assert.Equal(receipt.Id, result.Data!.Id);
        Assert.Equal(initial ? "new" : "old", receipt.Description);
        Assert.Equal(initial ? "2" : "1", receipt.PageNumber);
        Assert.Equal(initial ? 7 : 2, item.Quantity);
        Assert.Equal(itemId, item.Id);
        Assert.Equal(warehousePermission ? requestedWarehouse.Id : warehouse.Id, item.WarehouseId);
        Assert.Equal(invoice ? status : InvoiceStatus.HasInvoice, item.InvoiceStatus);
        Assert.Equal(invoice ? (status.HasValue ? "NEW-INVOICE" : null) : "OLD-INVOICE",
            invoice ? item.Invoice?.InvoiceNumber : oldInvoice.InvoiceNumber);
        Assert.Equal(receiptPermission ? "NEW-RECEIPT" : "OLD-RECEIPT", item.ReceiptNumber);
        Assert.Equal(item.InvoiceStatus, result.Data.Items.Single().InvoiceStatus);
        await context.UnitOfWork.Received(1).SaveAsync(Arg.Any<CancellationToken>());
        await context.UnitOfWork.Received(1).CommitTransaction(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateInitialEntry_PreservesRequestedItemOrder()
    {
        await using var context = new ApplicationTestContext();
        var warehouse = new StorageWarehouse("Warehouse", null);
        var person = new Person("Deliverer", "");
        var unit = new UnitOfMeasure("Unit", null);
        var firstProduct = new Product("First", "001", unit.Id, null);
        var secondProduct = new Product("Second", "002", unit.Id, null);
        typeof(Product).GetProperty(nameof(Product.UnitOfMeasure))!.SetValue(firstProduct, unit);
        typeof(Product).GetProperty(nameof(Product.UnitOfMeasure))!.SetValue(secondProduct, unit);

        var receipt = new GoodsReceipt(DateTimeOffset.UtcNow, null, person.Id, "1");
        typeof(GoodsReceipt).GetProperty(nameof(GoodsReceipt.Deliverer))!.SetValue(receipt, person);
        receipt.AddItem(firstProduct.Id, warehouse.Id, null, null, null, 1, null, null, 0);
        receipt.AddItem(secondProduct.Id, warehouse.Id, null, null, null, 1, null, null, 1);
        var storedItems = receipt.Items.ToArray();
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Product))!
            .SetValue(storedItems[0], firstProduct);
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Product))!
            .SetValue(storedItems[1], secondProduct);
        foreach (var item in storedItems)
            typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Warehouse))!
                .SetValue(item, warehouse);

        Register(context, new MemoryRepository<StorageWarehouse>([warehouse]));
        Register(context, new MemoryRepository<Person>([person]));
        Register(context, new MemoryRepository<Product>([firstProduct, secondProduct]));
        Register(context, new MemoryRepository<UnitOfMeasure>([unit]));
        Register(context, new MemoryRepository<Supplier>([]));
        Register(context, new MemoryRepository<Invoice>([]));
        Register(context, new MemoryRepository<GoodsReceipt>([receipt]));
        Register(context, new MemoryRepository<GoodsReceiptItem>(storedItems.ToList()));

        CreateGoodsReceiptItem CreateItem(Product product) => new(
            product.Id, null, null, null, warehouse.Id, null, null, null, null, null,
            1, null, null);
        var values = new CreateGoodsReceiptCommand(
            receipt.EnteredAtUtc, null, person.Id, null, "1",
            [CreateItem(secondProduct), CreateItem(firstProduct)]);

        var result = await context.Sender.Send(
            new UpdateGoodsReceiptCommand(
                receipt.Id, values, true, true, true, receipt.ConcurrencyStamp));

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [secondProduct.Id, firstProduct.Id],
            result.Data!.Items.Select(item => item.ProductId));
        Assert.Equal(1, storedItems.Single(item => item.ProductId == firstProduct.Id).SortOrder);
        Assert.Equal(0, storedItems.Single(item => item.ProductId == secondProduct.Id).SortOrder);
    }

    [Fact]
    public async Task Update_UpdatesMultipleRowsForSameProduct_Independently()
    {
        await using var context = new ApplicationTestContext();
        var warehouse = new StorageWarehouse("Warehouse", null);
        var person = new Person("Deliverer", "");
        var unit = new UnitOfMeasure("Unit", null);
        var product = new Product("Product", "001", unit.Id, null);
        typeof(Product).GetProperty(nameof(Product.UnitOfMeasure))!.SetValue(product, unit);

        var receipt = new GoodsReceipt(DateTimeOffset.UtcNow, null, person.Id, "1");
        typeof(GoodsReceipt).GetProperty(nameof(GoodsReceipt.Deliverer))!.SetValue(receipt, person);
        receipt.AddItem(product.Id, warehouse.Id, null, null, null, 1, null, null, 0);
        receipt.AddItem(product.Id, warehouse.Id, null, null, null, 2, null, null, 1);
        var storedItems = receipt.Items.ToList();
        var storedIds = storedItems.Select(item => item.Id).ToArray();
        foreach (var storedItem in storedItems)
        {
            typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Product))!
                .SetValue(storedItem, product);
            typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Warehouse))!
                .SetValue(storedItem, warehouse);
        }

        Register(context, new MemoryRepository<StorageWarehouse>([warehouse]));
        Register(context, new MemoryRepository<Person>([person]));
        Register(context, new MemoryRepository<Product>([product]));
        Register(context, new MemoryRepository<UnitOfMeasure>([unit]));
        Register(context, new MemoryRepository<Supplier>([]));
        Register(context, new MemoryRepository<Invoice>([]));
        Register(context, new MemoryRepository<GoodsReceipt>([receipt]));
        Register(context, new MemoryRepository<GoodsReceiptItem>(storedItems));

        CreateGoodsReceiptItem Item(decimal quantity) => new(
            product.Id, null, null, null, warehouse.Id, null, null, null, null, null,
            quantity, null, null);
        var values = new CreateGoodsReceiptCommand(
            receipt.EnteredAtUtc, null, person.Id, null, "1", [Item(3), Item(4)]);

        var result = await context.Sender.Send(
            new UpdateGoodsReceiptCommand(
                receipt.Id, values, true, true, true, receipt.ConcurrencyStamp));

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Data!.Items.Count);
        Assert.Equal([3m, 4m], result.Data.Items.Select(item => item.Quantity));
        Assert.Equal(storedIds, storedItems.Select(item => item.Id));
        Assert.Equal(2, storedItems.Count);
    }

    [Fact]
    public async Task Update_WithoutPermissions_DoesNotWrite()
    {
        await using var context = new ApplicationTestContext();
        var result = await context.Sender.Send(
            new UpdateGoodsReceiptCommand(Guid.NewGuid(), null!, false, false, false));
        Assert.False(result.IsSuccess);
        await context.UnitOfWork.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Update_WithStaleConcurrencyStamp_IsRejectedWithoutWriting()
    {
        await using var context = new ApplicationTestContext();
        var receipt = new GoodsReceipt(DateTimeOffset.UtcNow, null, Guid.NewGuid(), "1");
        Register(context, new MemoryRepository<GoodsReceipt>([receipt]));
        var staleStamp = Guid.NewGuid();
        while (staleStamp == receipt.ConcurrencyStamp) staleStamp = Guid.NewGuid();

        var result = await context.Sender.Send(new UpdateGoodsReceiptCommand(
            receipt.Id, null!, true, true, true, staleStamp));

        Assert.False(result.IsSuccess);
        Assert.Contains(ConcurrencyMessages.Conflict, result.Messages);
        await context.UnitOfWork.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Update_ReturnsError_WhenAllLinkedReceiptsExceedIssueQuantity()
    {
        await using var context = new ApplicationTestContext();
        var warehouse = new StorageWarehouse("انبار", null);
        var person = new Person("تحویل دهنده", "");
        var unit = new UnitOfMeasure("عدد", null);
        var product = new Product("کالا", "P-1", unit.Id, null);
        typeof(Product).GetProperty(nameof(Product.UnitOfMeasure))!.SetValue(product, unit);
        var issue = new GoodsIssue("OUT-1", DateTimeOffset.UtcNow.AddDays(-1), null, person.Id);
        var issueItem = issue.AddItem(product.Id, product.Code, 5, null, Guid.NewGuid(),
            "خروج", null, "واحد", null, 0);
        typeof(GoodsIssueItem).GetProperty(nameof(GoodsIssueItem.GoodsIssue))!.SetValue(issueItem, issue);
        var earlierReceipt = new GoodsReceipt(DateTimeOffset.UtcNow.AddHours(-1), null, person.Id, "1");
        earlierReceipt.AddItem(product.Id, warehouse.Id, null, null, null, 4, null, null, 0);
        earlierReceipt.Items.Single().SetGoodsIssueItem(issueItem);
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.GoodsReceipt))!
            .SetValue(earlierReceipt.Items.Single(), earlierReceipt);
        var currentReceipt = new GoodsReceipt(DateTimeOffset.UtcNow, null, person.Id, "2");
        currentReceipt.AddItem(product.Id, warehouse.Id, null, null, null, 1, null, null, 0);
        currentReceipt.Items.Single().SetGoodsIssueItem(issueItem);
        typeof(GoodsReceipt).GetProperty(nameof(GoodsReceipt.Deliverer))!
            .SetValue(currentReceipt, person);
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Product))!
            .SetValue(currentReceipt.Items.Single(), product);
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Warehouse))!
            .SetValue(currentReceipt.Items.Single(), warehouse);

        Register(context, new MemoryRepository<StorageWarehouse>([warehouse]));
        Register(context, new MemoryRepository<Person>([person]));
        Register(context, new MemoryRepository<Product>([product]));
        Register(context, new MemoryRepository<UnitOfMeasure>([unit]));
        Register(context, new MemoryRepository<Supplier>([]));
        Register(context, new MemoryRepository<Invoice>([]));
        Register(context, new MemoryRepository<GoodsIssue>([issue]));
        Register(context, new MemoryRepository<GoodsIssueItem>([issueItem]));
        Register(context, new MemoryRepository<GoodsReceipt>([earlierReceipt, currentReceipt]));
        Register(context, new MemoryRepository<GoodsReceiptItem>(
            [earlierReceipt.Items.Single(), currentReceipt.Items.Single()]));

        var values = new CreateGoodsReceiptCommand(currentReceipt.EnteredAtUtc, null,
            person.Id, null, "2", [new CreateGoodsReceiptItem(product.Id, null, null, null,
                warehouse.Id, null, null, null, null, null, 2, null, null, "OUT-1")]);
        var result = await context.Sender.Send(new UpdateGoodsReceiptCommand(
            currentReceipt.Id, values, true, true, true, currentReceipt.ConcurrencyStamp));

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Messages, message => message.Contains("عدم تطبیق تعداد/مقدار"));
        Assert.Equal(1, currentReceipt.Items.Single().Quantity);
        await context.UnitOfWork.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());

        var valid = await context.Sender.Send(new UpdateGoodsReceiptCommand(
            currentReceipt.Id, values with { Items = [values.Items.Single() with { Quantity = 1 }] },
            true, true, true, currentReceipt.ConcurrencyStamp));
        Assert.True(valid.IsSuccess);
        Assert.Equal(issueItem.Id, valid.Data!.Items.Single().GoodsIssueItemId);
        Assert.Equal("OUT-1", valid.Data.Items.Single().IssueNumber);
        Assert.Equal(currentReceipt.EnteredAtUtc, issueItem.ReturnAtUtc);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, false, false, false)]
    public async Task Update_ReturnLink_UsesOnlyReturnableRowsAndHonorsSelection(
        bool secondReturnable, bool selectSecond, bool invalidSelection, bool expectedSuccess, bool firstReturnable = true)
    {
        await using var context = new ApplicationTestContext();
        var person = new Person("تحویل‌دهنده", "");
        var unit = new UnitOfMeasure("عدد", null);
        var product = new Product("کالا", "P-1", unit.Id, null);
        typeof(Product).GetProperty(nameof(Product.UnitOfMeasure))!.SetValue(product, unit);
        var issue = new GoodsIssue("OUT-1", DateTimeOffset.UtcNow.AddDays(-1), null, person.Id);
        var first = issue.AddItem(product.Id, product.Code, 5, "A", null, null,
            GoodsIssueExitReason.Repair, firstReturnable, "اول", null, null, 0);
        var second = issue.AddItem(product.Id, product.Code, 5, "B", null, null,
            GoodsIssueExitReason.Repair, secondReturnable, "دوم", null, null, 1);
        foreach (var row in issue.Items)
            typeof(GoodsIssueItem).GetProperty(nameof(GoodsIssueItem.GoodsIssue))!.SetValue(row, issue);
        var receipt = new GoodsReceipt(DateTimeOffset.UtcNow, null, person.Id, "1");
        receipt.AddItem(product.Id, null, null, null, null, 1, null, null, 0);
        typeof(GoodsReceipt).GetProperty(nameof(GoodsReceipt.Deliverer))!.SetValue(receipt, person);
        typeof(GoodsReceiptItem).GetProperty(nameof(GoodsReceiptItem.Product))!.SetValue(receipt.Items.Single(), product);
        Register(context, new MemoryRepository<Person>([person]));
        Register(context, new MemoryRepository<Product>([product]));
        Register(context, new MemoryRepository<UnitOfMeasure>([unit]));
        Register(context, new MemoryRepository<StorageWarehouse>([]));
        Register(context, new MemoryRepository<Supplier>([]));
        Register(context, new MemoryRepository<Invoice>([]));
        Register(context, new MemoryRepository<GoodsIssue>([issue]));
        Register(context, new MemoryRepository<GoodsIssueItem>([first, second]));
        Register(context, new MemoryRepository<GoodsReceipt>([receipt]));
        Register(context, new MemoryRepository<GoodsReceiptItem>([receipt.Items.Single()]));
        var candidates = await context.Sender.Send(new Warehouse.Application.Features.Inventory.GoodsReceipts
            .Queries.GetReturnableGoodsIssueItems.GetReturnableGoodsIssueItemsQuery("OUT-1", product.Id, product.Code));
        Assert.True(candidates.IsSuccess);
        Assert.Equal((firstReturnable ? 1 : 0) + (secondReturnable ? 1 : 0), candidates.Data!.Count);
        Assert.Equal(firstReturnable, candidates.Data.Any(row => row.Id == first.Id && row.RowNumber == 1));
        Assert.Equal(secondReturnable, candidates.Data.Any(row => row.Id == second.Id));
        var selected = invalidSelection ? Guid.NewGuid() : selectSecond ? second.Id : (Guid?)null;
        var values = new CreateGoodsReceiptCommand(receipt.EnteredAtUtc, null, person.Id, null, "1",
            [new CreateGoodsReceiptItem(product.Id, null, null, null, null, null, null, null, null,
                null, 1, null, null, "OUT-1", receipt.Items.Single().Id, selected)]);

        var result = await context.Sender.Send(new UpdateGoodsReceiptCommand(receipt.Id, values,
            true, true, true, receipt.ConcurrencyStamp));

        Assert.Equal(expectedSuccess, result.IsSuccess);
        if (expectedSuccess)
        {
            var target = selectSecond ? second : first;
            var other = selectSecond ? first : second;
            Assert.Equal(target.Id, result.Data!.Items.Single().GoodsIssueItemId);
            Assert.Equal(receipt.EnteredAtUtc, target.ReturnAtUtc);
            Assert.Null(other.ReturnAtUtc);
        }
        else
        {
            Assert.Null(receipt.Items.Single().GoodsIssueItemId);
            Assert.Null(first.ReturnAtUtc);
            Assert.Null(second.ReturnAtUtc);
            await context.UnitOfWork.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
        }
    }

    private static void Register<T>(
        ApplicationTestContext context, MemoryRepository<T> repository) where T : Entity<Guid> =>
        context.UnitOfWork.Repository<T>().Returns(repository);

    private sealed class MemoryRepository<T>(List<T> data)
        : IRepositoryAsync<T, Guid> where T : Entity<Guid>
    {
        public IQueryable<T> Entities => data.AsQueryable();
        public Task<T?> GetByIdAsync(Guid id, CancellationToken token = default) =>
            Task.FromResult(data.FirstOrDefault(x => x.Id == id));
        public Task<IReadOnlyList<T>> GetAllAsync(CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<T>>(data);
        public Task<IReadOnlyList<T>> GetPagedResponseAsync(int page, int size, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<T>>(data.Skip((page - 1) * size).Take(size).ToList());
        public Task<int> CountAsync(IQueryable<T> query, CancellationToken token = default) =>
            Task.FromResult(query.Count());
        public Task<IReadOnlyList<T>> ToListAsync(IQueryable<T> query, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<T>>(query.ToList());
        public Task<IReadOnlyList<TResult>> ToListAsync<TResult>(
            IQueryable<TResult> query, CancellationToken token = default) =>
            Task.FromResult<IReadOnlyList<TResult>>(query.ToList());
        public Task<T> AddAsync(T entity, CancellationToken token = default)
        {
            data.Add(entity);
            return Task.FromResult(entity);
        }
        public Task UpdateAsync(T entity, CancellationToken token = default) => Task.CompletedTask;
        public Task DeleteAsync(T entity, CancellationToken token = default)
        {
            data.Remove(entity);
            return Task.CompletedTask;
        }
    }
}
