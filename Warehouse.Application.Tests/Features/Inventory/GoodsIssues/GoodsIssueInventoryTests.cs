using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Application.Features.Inventory;
using Warehouse.Application.Features.Inventory.GoodsIssues.Commands.SaveGoodsIssue;
using Warehouse.Application.Features.Inventory.GoodsIssues.Commands.DeleteGoodsIssue;
using Warehouse.Domain.Common;
using Warehouse.Domain.Entities;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Tests.Features.Inventory.GoodsIssues;

public sealed class GoodsIssueInventoryTests
{
    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(false, false, 8)]
    [InlineData(true, false, 4)]
    [InlineData(false, true, 7)]
    [InlineData(true, true, 2)]
    public async Task Edit_ReconcilesPreviousAndNewStock_AndRepeatedSaveDoesNotDuplicate(
        bool changeWarehouse, bool changeProduct, int quantity)
    {
        await using var context = new ApplicationTestContext();
        var oldWarehouse = Guid.NewGuid();
        var oldProduct = Guid.NewGuid();
        var newWarehouse = changeWarehouse ? Guid.NewGuid() : oldWarehouse;
        var newProduct = changeProduct ? Guid.NewGuid() : oldProduct;
        var issue = new GoodsIssue("OUT-1", DateTimeOffset.UtcNow, null, Guid.NewGuid());
        var item = issue.AddItem(oldProduct, "P1", 5, null, null, null, null, null, null, 0);
        item.SetWarehouse(oldWarehouse);
        var oldBalance = new WarehouseStockBalance(oldWarehouse, oldProduct, 15);
        var balances = new List<WarehouseStockBalance> { oldBalance };
        var newBalance = oldBalance;
        if (changeWarehouse || changeProduct)
        {
            newBalance = new WarehouseStockBalance(newWarehouse, newProduct, 20);
            balances.Add(newBalance);
        }
        var original = new StockMovement(oldWarehouse, oldProduct, -5, InventoryMovementType.GoodsIssue,
            Guid.NewGuid(), DateTimeOffset.UtcNow, issue.Id, item.Id);
        var history = new List<StockMovement> { original };
        GoodsIssueInventoryTestData.Register(context, balances);
        GoodsIssueInventoryTestData.Register(context, history);
        item.Update(newProduct, "P2", quantity, null, null, null, GoodsIssueExitReason.Other, true, null, null, null, 0);
        item.SetWarehouse(newWarehouse);
        var service = new InventoryMovementService(context.UnitOfWork, TimeProvider.System);
        var result = await service.SynchronizeGoodsIssueAsync(issue.Id, [item], default);
        Assert.True(result.IsSuccess);
        Assert.Equal(changeWarehouse || changeProduct ? 20 : 20 - quantity, oldBalance.Quantity);
        Assert.Equal(20 - quantity, newBalance.Quantity);
        Assert.Equal(-quantity, history.Sum(movement => movement.QuantityDelta));
        Assert.Equal(-5, original.QuantityDelta);
        var count = history.Count;
        // A fresh request reloads the persisted movement history.
        var retry = new InventoryMovementService(context.UnitOfWork, TimeProvider.System);
        Assert.True((await retry.SynchronizeGoodsIssueAsync(issue.Id, [item], default)).IsSuccess);
        Assert.Equal(count, history.Count);
        Assert.Equal(20 - quantity, newBalance.Quantity);
    }

    [Fact]
    public async Task InsufficientStock_AllowsNegativeBalanceAndRecordsAllLines()
    {
        await using var context = new ApplicationTestContext();
        var warehouse = Guid.NewGuid();
        var product = Guid.NewGuid();
        var issue = new GoodsIssue("OUT", DateTimeOffset.UtcNow, null, Guid.NewGuid());
        foreach (var quantity in new[] { 3, 4 })
            issue.AddItem(product, "P", quantity, null, null, null, null, null, null, 0).SetWarehouse(warehouse);
        var balance = new WarehouseStockBalance(warehouse, product, 6);
        var history = new List<StockMovement>();
        GoodsIssueInventoryTestData.Register(context, new List<WarehouseStockBalance> { balance });
        GoodsIssueInventoryTestData.Register(context, history);
        var result = await new InventoryMovementService(context.UnitOfWork, TimeProvider.System)
            .SynchronizeGoodsIssueAsync(issue.Id, issue.Items.ToArray(), default);
        Assert.True(result.IsSuccess);
        Assert.Equal(-1, balance.Quantity);
        Assert.Equal(2, history.Count);
        Assert.Equal(-7, history.Sum(entry => entry.QuantityDelta));
    }

    [Fact]
    public async Task RemovingLine_RestoresOnlyItsPreviouslyRecordedStock()
    {
        await using var context = new ApplicationTestContext();
        var warehouse = Guid.NewGuid();
        var product = Guid.NewGuid();
        var issue = new GoodsIssue("OUT", DateTimeOffset.UtcNow, null, Guid.NewGuid());
        var retained = issue.AddItem(product, "P", 3, null, null, null, null, null, null, 0);
        retained.SetWarehouse(warehouse);
        var removed = issue.AddItem(product, "P", 5, null, null, null, null, null, null, 1);
        var history = new List<StockMovement>
        {
            new(warehouse, product, -3, InventoryMovementType.GoodsIssue, Guid.NewGuid(), DateTimeOffset.UtcNow, issue.Id, retained.Id),
            new(warehouse, product, -5, InventoryMovementType.GoodsIssue, Guid.NewGuid(), DateTimeOffset.UtcNow, issue.Id, removed.Id)
        };
        var balance = new WarehouseStockBalance(warehouse, product, 12);
        GoodsIssueInventoryTestData.Register(context, history);
        GoodsIssueInventoryTestData.Register(context, new List<WarehouseStockBalance> { balance });
        Assert.True((await new InventoryMovementService(context.UnitOfWork, TimeProvider.System)
            .SynchronizeGoodsIssueAsync(issue.Id, [retained], default)).IsSuccess);
        Assert.Equal(17, balance.Quantity);
        Assert.Equal(-3, history.Sum(entry => entry.QuantityDelta));
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(30, true)]
    public async Task Save_PersistsWarehouseAndInventoryAtomically(int quantity, bool succeeds)
    {
        await using var context = new ApplicationTestContext();
        var person = new Person("خارج‌کننده", "");
        var unit = new UnitOfMeasure("عدد", null);
        var product = new Product("کالا", "P", unit.Id, null);
        var warehouse = new StorageWarehouse("انبار", null);
        var destination = new GoodsIssueDestination("مقصد", null);
        var issues = new List<GoodsIssue>();
        var repository = GoodsIssueInventoryTestData.Register(context, issues);
        repository.ToListAsync(Arg.Any<IQueryable<GoodsIssueSummary>>(), Arg.Any<CancellationToken>())
            .Returns(_ => new List<GoodsIssueSummary> { new() { Id = issues.Single().Id } });
        GoodsIssueInventoryTestData.Register(context, new List<Person> { person });
        GoodsIssueInventoryTestData.Register(context, new List<UnitOfMeasure> { unit });
        GoodsIssueInventoryTestData.Register(context, new List<Product> { product });
        GoodsIssueInventoryTestData.Register(context, new List<StorageWarehouse> { warehouse });
        GoodsIssueInventoryTestData.Register(context, new List<GoodsIssueDestination> { destination });
        GoodsIssueInventoryTestData.Register(context, new List<Supplier>());
        var balance = new WarehouseStockBalance(warehouse.Id, product.Id, 20);
        GoodsIssueInventoryTestData.Register(context, new List<WarehouseStockBalance> { balance });
        var history = new List<StockMovement>();
        GoodsIssueInventoryTestData.Register(context, history);
        var result = await context.Sender.Send(new SaveGoodsIssueCommand(null, "OUT", DateTimeOffset.UtcNow,
            null, person.Id, null, [new SaveGoodsIssueItem(product.Id, product.Code, quantity, null,
                destination.Id, null, GoodsIssueExitReason.Other, null, null, null, WarehouseId: warehouse.Id)]));
        Assert.Equal(succeeds, result.IsSuccess);
        Assert.Equal(warehouse.Id, issues.Single().Items.Single().WarehouseId);
        Assert.Equal(succeeds ? 20 - quantity : 20, balance.Quantity);
        if (succeeds)
        {
            Assert.Equal(-quantity, Assert.Single(history).QuantityDelta);
            await context.UnitOfWork.Received(1).SaveAsync(Arg.Any<CancellationToken>());
            await context.UnitOfWork.Received(1).CommitTransaction(Arg.Any<CancellationToken>());
            var issue = issues.Single();
            var line = issue.Items.Single();
            var otherWarehouse = new StorageWarehouse("انبار دوم", null);
            var otherBalance = new WarehouseStockBalance(otherWarehouse.Id, product.Id, 10);
            GoodsIssueInventoryTestData.Register(context, new List<StorageWarehouse> { warehouse, otherWarehouse });
            GoodsIssueInventoryTestData.Register(context, new List<WarehouseStockBalance> { balance, otherBalance });
            GoodsIssueInventoryTestData.Register(context, issue.Items.ToList());
            var edit = await context.Sender.Send(new SaveGoodsIssueCommand(issue.Id, "OUT", issue.IssuedAtUtc,
                null, person.Id, null, [new SaveGoodsIssueItem(product.Id, product.Code, 2, null,
                    destination.Id, null, GoodsIssueExitReason.Other, null, null, null,
                    WarehouseId: otherWarehouse.Id, Id: line.Id)], issue.ConcurrencyStamp));
            Assert.True(edit.IsSuccess, string.Join("; ", edit.Messages));
            Assert.Equal(otherWarehouse.Id, line.WarehouseId);
            Assert.Equal(2, line.Quantity);
            Assert.Equal(20, balance.Quantity);
            Assert.Equal(8, otherBalance.Quantity);
            Assert.Equal(-2, history.Sum(entry => entry.QuantityDelta));
        }
        else
        {
            Assert.Empty(history);
            await context.UnitOfWork.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
            await context.UnitOfWork.Received(1).RollBackTransaction(Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task DeleteDocument_RestoresStock()
    {
        await using var context = new ApplicationTestContext();
        var issue = new GoodsIssue("OUT", DateTimeOffset.UtcNow, null, Guid.NewGuid());
        var warehouse = Guid.NewGuid();
        var product = Guid.NewGuid();
        var history = new List<StockMovement> { new(warehouse, product, -4, InventoryMovementType.GoodsIssue,
            Guid.NewGuid(), DateTimeOffset.UtcNow, issue.Id, Guid.NewGuid()) };
        var balance = new WarehouseStockBalance(warehouse, product, 16);
        GoodsIssueInventoryTestData.Register(context, new List<GoodsIssue> { issue });
        GoodsIssueInventoryTestData.Register(context, new List<GoodsReceiptItem>());
        GoodsIssueInventoryTestData.Register(context, new List<WarehouseStockBalance> { balance });
        GoodsIssueInventoryTestData.Register(context, history);
        Assert.True((await context.Sender.Send(new DeleteGoodsIssueCommand(issue.Id))).IsSuccess);
        Assert.Equal(20, balance.Quantity);
        Assert.Equal(0, history.Sum(entry => entry.QuantityDelta));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Save_RequiresWarehouse(string? warehouse)
    {
        await using var context = new ApplicationTestContext();
        await Assert.ThrowsAsync<ValidationException>(() => context.Sender.Send(new SaveGoodsIssueCommand(
            null, "OUT", DateTimeOffset.UtcNow, null, Guid.NewGuid(), null,
            [new SaveGoodsIssueItem(Guid.NewGuid(), "P", 1, null, Guid.NewGuid(), null,
                GoodsIssueExitReason.Other, null, null, null, WarehouseId: warehouse is null ? null : Guid.Parse(warehouse))])));
        await context.UnitOfWork.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
    }
}

internal static class GoodsIssueInventoryTestData
{
    internal static IRepositoryAsync<T, Guid> Register<T>(ApplicationTestContext context, List<T> values) where T : Entity<Guid>
    {
        var repository = Substitute.For<IRepositoryAsync<T, Guid>>();
        repository.Entities.Returns(_ => values.AsQueryable());
        repository.GetByIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => values.FirstOrDefault(value => value.Id == call.Arg<Guid>()));
        repository.CountAsync(Arg.Any<IQueryable<T>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IQueryable<T>>().Count());
        repository.ToListAsync(Arg.Any<IQueryable<T>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IQueryable<T>>().ToList());
        repository.AddAsync(Arg.Any<T>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var item = call.Arg<T>(); values.Add(item); return item;
        });
        repository.When(value => value.DeleteAsync(Arg.Any<T>(), Arg.Any<CancellationToken>()))
            .Do(call => values.Remove(call.Arg<T>()));
        context.UnitOfWork.Repository<T>().Returns(repository);
        return repository;
    }
}
