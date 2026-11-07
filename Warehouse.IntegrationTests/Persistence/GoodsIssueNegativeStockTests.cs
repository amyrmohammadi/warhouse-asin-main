using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Features.Inventory.GoodsIssues.Commands.DeleteGoodsIssue;
using Warehouse.Application.Features.Inventory.GoodsIssues.Commands.SaveGoodsIssue;
using Warehouse.Application.Features.Inventory.WarehouseStocks;
using Warehouse.Domain.Entities;
using Warehouse.Domain.Enums;

namespace Warehouse.IntegrationTests.Persistence;

public sealed class GoodsIssueNegativeStockTests(ReceiptInventoryDatabase database) : IClassFixture<ReceiptInventoryDatabase>
{
    [Fact]
    public async Task MissingStock_IssueEditsAndDeletion_PersistNegativeBalancesAndReconcileHistory()
    {
        var seed = await database.Seed();
        var command = new SaveGoodsIssueCommand(null, Guid.NewGuid().ToString(), ReceiptInventoryDatabase.Now,
            null, seed.Person, null, [new SaveGoodsIssueItem(seed.Product, seed.Code, 5, null, null,
                "Destination-" + Guid.NewGuid(), GoodsIssueExitReason.Other, null, null, null, WarehouseId: seed.A)]);
        var saved = await database.Send(command);
        Assert.True(saved.IsSuccess, string.Join("; ", saved.Messages));
        var issue = saved.Data!;
        Assert.Equal(-5, await database.Quantity(seed.A, seed.Product));
        var line = issue.Items.Single();
        var item = command.Items.Single() with { Id = line.Id, DestinationId = line.DestinationId, DestinationTitle = null, Quantity = 8 };
        var edit = await database.Send(command with { Id = issue.Id, ConcurrencyStamp = issue.ConcurrencyStamp, Items = [item] });
        Assert.True(edit.IsSuccess, string.Join("; ", edit.Messages));
        Assert.Equal(-8, await database.Quantity(seed.A, seed.Product));
        item = item with { WarehouseId = seed.B, Quantity = 3 };
        edit = await database.Send(command with { Id = issue.Id, ConcurrencyStamp = edit.Data!.ConcurrencyStamp, Items = [item] });
        Assert.True(edit.IsSuccess, string.Join("; ", edit.Messages));
        Assert.Equal(0, await database.Quantity(seed.A, seed.Product));
        Assert.Equal(-3, await database.Quantity(seed.B, seed.Product));
        var product = await database.Read(async db =>
        {
            var original = await db.Products.FindAsync(seed.Product);
            var replacement = new Product("Replacement-" + Guid.NewGuid(), Guid.NewGuid().ToString(), original!.UnitOfMeasureId, null);
            db.Add(replacement);
            await db.SaveChangesAsync();
            return replacement;
        });
        item = item with { ProductId = product.Id, ProductCode = product.Code, Quantity = 4 };
        edit = await database.Send(command with { Id = issue.Id, ConcurrencyStamp = edit.Data!.ConcurrencyStamp, Items = [item] });
        Assert.True(edit.IsSuccess, string.Join("; ", edit.Messages));
        Assert.Equal(0, await database.Quantity(seed.B, seed.Product));
        Assert.Equal(-4, await database.Quantity(seed.B, product.Id));
        Assert.True((await database.Send(new DeleteGoodsIssueCommand(issue.Id))).IsSuccess);
        Assert.Equal(0, await database.Quantity(seed.B, product.Id));
        Assert.Equal(0, (await database.Movements(issue.Id)).Sum(entry => entry.QuantityDelta));
    }

    [Fact]
    public async Task ReceiptAndAdjustment_WorkWithAnExistingNegativeBalance()
    {
        var seed = await database.Seed();
        var result = await database.Send(new SaveGoodsIssueCommand(null, Guid.NewGuid().ToString(), ReceiptInventoryDatabase.Now,
            null, seed.Person, null, [new SaveGoodsIssueItem(seed.Product, seed.Code, 5, null, null,
                "Destination-" + Guid.NewGuid(), GoodsIssueExitReason.Other, null, null, null, WarehouseId: seed.A)]));
        Assert.True(result.IsSuccess, string.Join("; ", result.Messages));
        Assert.True((await database.Send(seed.Create(seed.A, 3))).IsSuccess);
        Assert.Equal(-2, await database.Quantity(seed.A, seed.Product));
        var row = (await database.Send(new GetWarehouseStocksQuery { WarehouseId = seed.A, ProductId = seed.Product })).Data!.Items.Single();
        Assert.Equal(-2, row.CurrentQuantity);
        Assert.True((await database.Send(new AdjustWarehouseStockCommand(seed.A, seed.Product, -1,
            row.CurrentQuantity, row.RowVersion, "اصلاح شمارش"))).IsSuccess);
        Assert.Equal(-1, await database.Quantity(seed.A, seed.Product));
        Assert.True((await database.Send(seed.Create(seed.A, 4))).IsSuccess);
        Assert.Equal(3, await database.Quantity(seed.A, seed.Product));
    }
}
