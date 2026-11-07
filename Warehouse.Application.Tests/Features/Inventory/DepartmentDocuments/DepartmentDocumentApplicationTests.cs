using Warehouse.Application.Common.Concurrency;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Application.Common.Models.MasterData;
using Warehouse.Application.Features.Inventory;
using Warehouse.Application.Features.Inventory.DepartmentDocuments;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Commands.SaveDepartmentDelivery;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Commands.DeleteDepartmentDelivery;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Queries.GetDepartmentDeliveryById;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Queries.GetDepartmentDeliveries;
using Warehouse.Application.Features.Inventory.DepartmentReceipts.Commands.SaveDepartmentReceipt;
using Warehouse.Application.Features.Inventory.DepartmentReceipts.Commands.DeleteDepartmentReceipt;
using Warehouse.Application.Features.Inventory.DepartmentReceipts.Queries.GetDepartmentReceiptById;
using Warehouse.Application.Features.Inventory.DepartmentReceipts.Queries.GetDepartmentReceipts;
using Warehouse.Domain.Common;
using Warehouse.Domain.Entities;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Tests.Features.Inventory.DepartmentDocuments;

public sealed class DepartmentDocumentApplicationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveEditMoveReplaceRemoveAndDelete_ReconcileStockAndPreserveLedger(bool receipt)
    {
        await using var data = new DocumentFixture(receipt);
        var created = await data.Save();
        Assert.True(created.Result.IsSuccess, string.Join("; ", created.Result.Messages));
        var document = created.Document!;
        var line = Assert.Single(document.Items);
        Assert.Equal(data.WarehouseA.Title, document.WarehouseTitle);
        Assert.Equal(data.Department.Title, document.DepartmentTitle);
        Assert.Equal(data.ProductA.Title, line.ProductTitle);
        Assert.Equal(data.Sign * 5, data.Quantity(data.WarehouseA.Id, data.ProductA.Id));
        var original = Assert.Single(data.Movements);
        Assert.Equal(data.MovementType, original.MovementType);
        Assert.Equal(document.Id, original.SourceDocumentId);
        Assert.Equal(line.Id, original.SourceLineId);
        Assert.Equal(DocumentFixture.Now, original.OccurredAtUtc);

        var metadata = await data.Save(id: document.Id, stamp: document.ConcurrencyStamp,
            items: [new(data.ProductA.Id, 5, "ASSET-1", "ویرایش توضیحات", line.Id)], description: "ویرایش سند");
        Assert.True(metadata.Result.IsSuccess);
        Assert.Single(data.Movements);
        Assert.NotEqual(document.ConcurrencyStamp, metadata.Document!.ConcurrencyStamp);
        var quantity = await data.Save(id: document.Id, stamp: metadata.Document.ConcurrencyStamp,
            items: [new(data.ProductA.Id, 8, Id: line.Id)]);
        Assert.True(quantity.Result.IsSuccess);
        Assert.Equal(data.Sign * 8, data.Quantity(data.WarehouseA.Id, data.ProductA.Id));
        Assert.Equal(data.Sign * 5, original.QuantityDelta);

        var moved = await data.Save(id: document.Id, stamp: quantity.Document!.ConcurrencyStamp,
            warehouse: data.WarehouseB.Id, items: [new(data.ProductB.Id, 3, Id: line.Id)]);
        Assert.True(moved.Result.IsSuccess, string.Join("; ", moved.Result.Messages));
        Assert.Equal(line.Id, Assert.Single(moved.Document!.Items).Id);
        Assert.Equal(0, data.Quantity(data.WarehouseA.Id, data.ProductA.Id));
        Assert.Equal(data.Sign * 3, data.Quantity(data.WarehouseB.Id, data.ProductB.Id));

        var added = await data.Save(id: document.Id, stamp: moved.Document.ConcurrencyStamp,
            warehouse: data.WarehouseB.Id, items: [new(data.ProductB.Id, 3, Id: line.Id), new(data.ProductA.Id, 2)]);
        Assert.True(added.Result.IsSuccess);
        var second = added.Document!.Items.Single(item => item.Id != line.Id);
        var removed = await data.Save(id: document.Id, stamp: added.Document.ConcurrencyStamp,
            warehouse: data.WarehouseB.Id, items: [new(data.ProductA.Id, 4, Id: second.Id)]);
        Assert.True(removed.Result.IsSuccess);
        Assert.Equal(0, data.Quantity(data.WarehouseB.Id, data.ProductB.Id));
        Assert.Equal(data.Sign * 4, data.Quantity(data.WarehouseB.Id, data.ProductA.Id));
        var count = data.Movements.Count;
        var stale = await data.Save(id: document.Id, stamp: added.Document.ConcurrencyStamp,
            warehouse: data.WarehouseB.Id, items: [new(data.ProductA.Id, 9, Id: second.Id)]);
        Assert.False(stale.Result.IsSuccess);
        Assert.Contains(ConcurrencyMessages.Conflict, stale.Result.Messages);
        Assert.Equal(count, data.Movements.Count);
        var staleDelete = await data.Delete(document.Id, added.Document.ConcurrencyStamp);
        Assert.False(staleDelete.IsSuccess);
        Assert.Equal(count, data.Movements.Count);

        var detail = await data.Detail(document.Id);
        Assert.Equal(data.WarehouseB.Id, detail.Document!.WarehouseId);
        Assert.Equal(second.Id, Assert.Single(detail.Document.Items).Id);
        Assert.True((await data.Delete(document.Id, removed.Document!.ConcurrencyStamp)).IsSuccess);
        Assert.Equal(0, data.Quantity(data.WarehouseB.Id, data.ProductA.Id));
        Assert.Equal(0, data.Movements.Sum(entry => entry.QuantityDelta));
        Assert.Contains(data.Movements, entry => entry.Id == original.Id && entry.QuantityDelta == data.Sign * 5);
        Assert.True(data.Movements.Count > count);
        Assert.Empty(data.Deliveries);
        Assert.Empty(data.Receipts);
        Assert.Empty(data.DeliveryItems);
        Assert.Empty(data.ReceiptItems);
        Assert.False((await data.Detail(document.Id)).Result.IsSuccess);
    }

    [Theory]
    [InlineData(false, "warehouse")]
    [InlineData(false, "department")]
    [InlineData(false, "person")]
    [InlineData(false, "product")]
    [InlineData(true, "warehouse")]
    [InlineData(true, "department")]
    [InlineData(true, "person")]
    [InlineData(true, "product")]
    public async Task MissingReferences_AreRejectedWithoutSaving(bool receipt, string missing)
    {
        await using var data = new DocumentFixture(receipt);
        var result = await data.Save(warehouse: missing == "warehouse" ? Guid.NewGuid() : null,
            department: missing == "department" ? Guid.NewGuid() : null,
            person: missing == "person" ? Guid.NewGuid() : null,
            items: missing == "product" ? [new(Guid.NewGuid(), 1)] : null);
        Assert.False(result.Result.IsSuccess);
        Assert.Empty(data.Movements);
        Assert.Empty(data.Balances);
        await data.Context.UnitOfWork.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
        await data.Context.UnitOfWork.Received(1).RollBackTransaction(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuplicateNumberForeignLineAndMissingDocument_AreRejected(bool receipt)
    {
        await using var data = new DocumentFixture(receipt);
        var first = (await data.Save()).Document!;
        var second = (await data.Save(number: "DOC-2")).Document!;
        var count = data.Movements.Count;
        Assert.False((await data.Save(number: " DOC-1 ")).Result.IsSuccess);
        var foreign = await data.Save(id: first.Id, stamp: first.ConcurrencyStamp,
            items: [new(data.ProductA.Id, 1, Id: second.Items.Single().Id)]);
        Assert.False(foreign.Result.IsSuccess);
        Assert.Contains(foreign.Result.Messages, message => message.Contains("متعلق"));
        Assert.False((await data.Save(id: Guid.NewGuid(), stamp: Guid.NewGuid())).Result.IsSuccess);
        Assert.False((await data.Delete(Guid.NewGuid(), Guid.NewGuid())).IsSuccess);
        Assert.Equal(count, data.Movements.Count);
        Assert.Equal(data.Sign * 10, data.Quantity(data.WarehouseA.Id, data.ProductA.Id));
    }

    [Theory]
    [InlineData(false, "zero")]
    [InlineData(false, "negative")]
    [InlineData(false, "precision")]
    [InlineData(false, "empty")]
    [InlineData(false, "new-line-id")]
    [InlineData(true, "zero")]
    [InlineData(true, "negative")]
    [InlineData(true, "precision")]
    [InlineData(true, "empty")]
    [InlineData(true, "new-line-id")]
    public async Task InvalidInput_IsRejectedBeforeTransaction(bool receipt, string invalid)
    {
        await using var data = new DocumentFixture(receipt);
        IReadOnlyCollection<SaveDepartmentDocumentItem> items = invalid switch
        {
            "zero" => [new(data.ProductA.Id, 0)],
            "negative" => [new(data.ProductA.Id, -1)],
            "precision" => [new(data.ProductA.Id, 0.0001m)],
            "new-line-id" => [new(data.ProductA.Id, 1, Id: Guid.NewGuid())],
            _ => []
        };
        await Assert.ThrowsAsync<ValidationException>(() => data.Save(items: items));
        await data.Context.UnitOfWork.DidNotReceive().BeginSerializableTransaction(Arg.Any<CancellationToken>());
        Assert.Empty(data.Movements);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ListFiltersPaginationAndOptions_AreAppliedBeforeMaterialization(bool receipt)
    {
        await using var data = new DocumentFixture(receipt);
        await data.Save(number: "DOC-1", person: data.Person.Id);
        await data.Save(number: "DOC-2", person: data.Person.Id);
        await data.Save(number: "DOC-3", warehouse: data.WarehouseB.Id);
        if (receipt)
        {
            var result = (await data.Context.Sender.Send(new GetDepartmentReceiptsQuery
            { WarehouseId = data.WarehouseA.Id, DepartmentId = data.Department.Id, DelivererPersonId = data.Person.Id,
                Search = data.ProductA.Code, DateFrom = DocumentFixture.Now.AddDays(-2), DateTo = DocumentFixture.Now,
                SortBy = "documentNumber", PageSize = 1, PageNumber = 2 })).Data!;
            Assert.Equal(3, result.TotalCount);
            Assert.Equal(2, result.FilteredCount);
            Assert.Equal("DOC-2", Assert.Single(result.Items).DocumentNumber);
        }
        else
        {
            var result = (await data.Context.Sender.Send(new GetDepartmentDeliveriesQuery
            { WarehouseId = data.WarehouseA.Id, DepartmentId = data.Department.Id, ReceiverPersonId = data.Person.Id,
                Search = data.ProductA.Code, DateFrom = DocumentFixture.Now.AddDays(-2), DateTo = DocumentFixture.Now,
                SortBy = "documentNumber", PageSize = 1, PageNumber = 2 })).Data!;
            Assert.Equal(3, result.TotalCount);
            Assert.Equal(2, result.FilteredCount);
            Assert.Equal("DOC-2", Assert.Single(result.Items).DocumentNumber);
        }
        var options = (await data.Context.Sender.Send(new GetDepartmentDocumentOptionsQuery())).Data!;
        Assert.Equal(2, options.Warehouses.Count);
        Assert.Equal(data.Department.Id, Assert.Single(options.Departments).Id);
        Assert.Equal(data.Person.Id, Assert.Single(options.People).Id);
    }

    [Fact]
    public async Task BothTypesShareBalances_ButKeepIndependentHistories()
    {
        await using var data = new DocumentFixture(false);
        var id = Guid.NewGuid();
        var delivery = new DepartmentDelivery("D", DocumentFixture.Now, data.WarehouseA.Id, data.Department.Id);
        var outgoing = delivery.AddItem(data.ProductA.Id, 5);
        var receipt = new DepartmentReceipt("R", DocumentFixture.Now, data.WarehouseA.Id, data.Department.Id);
        var incoming = receipt.AddItem(data.ProductA.Id, 3);
        var service = new InventoryMovementService(data.Context.UnitOfWork, new FixedClock());
        Assert.True((await service.SynchronizeDepartmentDeliveryAsync(id, data.WarehouseA.Id, [outgoing], default)).IsSuccess);
        Assert.True((await service.SynchronizeDepartmentReceiptAsync(id, data.WarehouseA.Id, [incoming], default)).IsSuccess);
        Assert.Equal(-2, data.Quantity(data.WarehouseA.Id, data.ProductA.Id));
        Assert.True((await service.SynchronizeDepartmentDeliveryAsync(id, data.WarehouseA.Id, [outgoing], default)).IsSuccess);
        Assert.True((await service.SynchronizeDepartmentReceiptAsync(id, data.WarehouseA.Id, [incoming], default)).IsSuccess);
        Assert.Equal(2, data.Movements.Count);
        Assert.True((await service.SynchronizeDepartmentReceiptAsync(id, data.WarehouseA.Id, [], default)).IsSuccess);
        Assert.Equal(-5, data.Quantity(data.WarehouseA.Id, data.ProductA.Id));
        Assert.True((await service.SynchronizeDepartmentDeliveryAsync(id, data.WarehouseA.Id, [], default)).IsSuccess);
        Assert.Equal(0, data.Quantity(data.WarehouseA.Id, data.ProductA.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StockRangeFailure_ValidatesAllLinesBeforeAddingMovements(bool receipt)
    {
        await using var data = new DocumentFixture(receipt);
        var balance = new WarehouseStockBalance(data.WarehouseA.Id, data.ProductB.Id, data.Sign * 999999999999999.999m);
        data.Balances.Add(balance);
        var service = new InventoryMovementService(data.Context.UnitOfWork, new FixedClock());
        Result result;
        if (receipt)
        {
            var document = new DepartmentReceipt("R", DocumentFixture.Now, data.WarehouseA.Id, data.Department.Id);
            document.AddItem(data.ProductA.Id, 1);
            document.AddItem(data.ProductB.Id, 1);
            result = await service.SynchronizeDepartmentReceiptAsync(document.Id, data.WarehouseA.Id, document.Items, default);
        }
        else
        {
            var document = new DepartmentDelivery("D", DocumentFixture.Now, data.WarehouseA.Id, data.Department.Id);
            document.AddItem(data.ProductA.Id, 1);
            document.AddItem(data.ProductB.Id, 1);
            result = await service.SynchronizeDepartmentDeliveryAsync(document.Id, data.WarehouseA.Id, document.Items, default);
        }
        Assert.False(result.IsSuccess);
        Assert.Empty(data.Movements);
        Assert.Single(data.Balances);
        Assert.Equal(data.Sign * 999999999999999.999m, balance.Quantity);
    }

    private sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow() => DocumentFixture.Now; }

    private sealed class DocumentFixture : IAsyncDisposable
    {
        public static readonly DateTimeOffset Now = new(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);
        public ApplicationTestContext Context { get; } = new(new FixedClock());
        public bool Receipt { get; }
        public int Sign => Receipt ? 1 : -1;
        public InventoryMovementType MovementType => Receipt ? InventoryMovementType.DepartmentReceipt : InventoryMovementType.DepartmentDelivery;
        public StorageWarehouse WarehouseA { get; } = new("انبار الف", null);
        public StorageWarehouse WarehouseB { get; } = new("انبار ب", null);
        public Department Department { get; } = new("واحد تولید", null);
        public Person Person { get; } = new("مسئول واحد", "");
        public Product ProductA { get; }
        public Product ProductB { get; }
        public List<DepartmentDelivery> Deliveries { get; } = [];
        public List<DepartmentReceipt> Receipts { get; } = [];
        public List<DepartmentDeliveryItem> DeliveryItems { get; } = [];
        public List<DepartmentReceiptItem> ReceiptItems { get; } = [];
        public List<WarehouseStockBalance> Balances { get; } = [];
        public List<StockMovement> Movements { get; } = [];
        public DocumentFixture(bool receipt)
        {
            Receipt = receipt;
            var unit = new UnitOfMeasure("عدد", null);
            ProductA = new Product("کالای اول", "P-FIRST", unit.Id, null);
            ProductB = new Product("کالای دوم", "P-SECOND", unit.Id, null);
            Set(ProductA, nameof(Product.UnitOfMeasure), unit);
            Set(ProductB, nameof(Product.UnitOfMeasure), unit);
            var warehouses = Register(new List<StorageWarehouse> { WarehouseA, WarehouseB });
            warehouses.ToListAsync(Arg.Any<IQueryable<TitledMasterDataSummary>>(), Arg.Any<CancellationToken>())
                .Returns(call => call.Arg<IQueryable<TitledMasterDataSummary>>().ToList());
            var departments = Register(new List<Department> { Department });
            departments.ToListAsync(Arg.Any<IQueryable<TitledMasterDataSummary>>(), Arg.Any<CancellationToken>())
                .Returns(call => call.Arg<IQueryable<TitledMasterDataSummary>>().ToList());
            var people = Register(new List<Person> { Person });
            people.ToListAsync(Arg.Any<IQueryable<PersonSummary>>(), Arg.Any<CancellationToken>())
                .Returns(call => call.Arg<IQueryable<PersonSummary>>().ToList());
            Register(new List<Product> { ProductA, ProductB });
            Register(Balances);
            Register(Movements);
            Register(DeliveryItems);
            Register(ReceiptItems);
            var deliveries = Register(Deliveries);
            deliveries.ToListAsync(Arg.Any<IQueryable<DepartmentDeliverySummary>>(), Arg.Any<CancellationToken>())
                .Returns(call => { BindGraphs(); return call.Arg<IQueryable<DepartmentDeliverySummary>>().ToList(); });
            var receipts = Register(Receipts);
            receipts.ToListAsync(Arg.Any<IQueryable<DepartmentReceiptSummary>>(), Arg.Any<CancellationToken>())
                .Returns(call => { BindGraphs(); return call.Arg<IQueryable<DepartmentReceiptSummary>>().ToList(); });
        }
        public decimal Quantity(Guid warehouse, Guid product) => Balances.SingleOrDefault(balance => balance.WarehouseId == warehouse && balance.ProductId == product)?.Quantity ?? 0;
        public async Task<(Result Result, DepartmentDocumentSummary? Document)> Save(Guid? id = null, Guid? stamp = null,
            string number = "DOC-1", Guid? warehouse = null, Guid? department = null, Guid? person = null,
            IReadOnlyCollection<SaveDepartmentDocumentItem>? items = null, string? description = null)
        {
            if (Receipt)
            {
                var result = await Context.Sender.Send(new SaveDepartmentReceiptCommand(id, number, Now.AddDays(-1),
                    warehouse ?? WarehouseA.Id, department ?? Department.Id, person, items ?? [new(ProductA.Id, 5)], description, stamp));
                return (result, result.Data);
            }
            else
            {
                var result = await Context.Sender.Send(new SaveDepartmentDeliveryCommand(id, number, Now.AddDays(-1),
                    warehouse ?? WarehouseA.Id, department ?? Department.Id, person, items ?? [new(ProductA.Id, 5)], description, stamp));
                return (result, result.Data);
            }
        }
        public async Task<(Result Result, DepartmentDocumentSummary? Document)> Detail(Guid id)
        {
            if (Receipt) { var result = await Context.Sender.Send(new GetDepartmentReceiptByIdQuery(id)); return (result, result.Data); }
            else { var result = await Context.Sender.Send(new GetDepartmentDeliveryByIdQuery(id)); return (result, result.Data); }
        }
        public Task<Result> Delete(Guid id, Guid stamp) => Receipt
            ? Context.Sender.Send(new DeleteDepartmentReceiptCommand(id, stamp))
            : Context.Sender.Send(new DeleteDepartmentDeliveryCommand(id, stamp));
        private void BindGraphs()
        {
            foreach (var document in Deliveries)
            {
                Set(document, nameof(document.Warehouse), document.WarehouseId == WarehouseA.Id ? WarehouseA : WarehouseB);
                Set(document, nameof(document.Department), Department);
                Set(document, nameof(document.ReceiverPerson), document.ReceiverPersonId.HasValue ? Person : null);
                foreach (var item in document.Items) Set(item, nameof(item.Product), item.ProductId == ProductA.Id ? ProductA : ProductB);
            }
            foreach (var document in Receipts)
            {
                Set(document, nameof(document.Warehouse), document.WarehouseId == WarehouseA.Id ? WarehouseA : WarehouseB);
                Set(document, nameof(document.Department), Department);
                Set(document, nameof(document.DelivererPerson), document.DelivererPersonId.HasValue ? Person : null);
                foreach (var item in document.Items) Set(item, nameof(item.Product), item.ProductId == ProductA.Id ? ProductA : ProductB);
            }
        }
        private static void Set(object entity, string property, object? value) => entity.GetType().GetProperty(property)!.SetValue(entity, value);
        private IRepositoryAsync<T, Guid> Register<T>(List<T> values) where T : Entity<Guid>
        {
            var repository = Substitute.For<IRepositoryAsync<T, Guid>>();
            repository.Entities.Returns(_ => { BindGraphs(); return values.AsQueryable(); });
            repository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => values.FirstOrDefault(value => value.Id == call.Arg<Guid>()));
            repository.CountAsync(Arg.Any<IQueryable<T>>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<IQueryable<T>>().Count());
            repository.ToListAsync(Arg.Any<IQueryable<T>>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<IQueryable<T>>().ToList());
            repository.AddAsync(Arg.Any<T>(), Arg.Any<CancellationToken>()).Returns(call => { var value = call.Arg<T>(); values.Add(value); return value; });
            repository.When(repo => repo.DeleteAsync(Arg.Any<T>(), Arg.Any<CancellationToken>())).Do(call => values.Remove(call.Arg<T>()));
            Context.UnitOfWork.Repository<T>().Returns(repository);
            return repository;
        }
        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }
}
