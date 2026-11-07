using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Features.Inventory.WarehouseStocks;
using Warehouse.Domain.Entities;
using Warehouse.Domain.Enums;

namespace Warehouse.IntegrationTests.Persistence;

public sealed class WarehouseTransferTests(ReceiptInventoryDatabase database) : IClassFixture<ReceiptInventoryDatabase>
{
    private static TransferWarehouseStockCommand Transfer(ReceiptInventorySeed seed, decimal quantity) =>
        new(Guid.NewGuid(), seed.A, seed.B, [new(seed.Product, quantity)], "انتقال برای مصرف");

    [Theory]
    [InlineData(10, 4)]
    [InlineData(0, 5)]
    public async Task Transfer_MovesBothSidesAndShowsCounterpartInHistory(decimal opening, decimal quantity)
    {
        var seed = await database.Seed();
        if (opening > 0)
            Assert.True((await database.Send(new RegisterOpeningBalancesCommand(seed.A, [new(seed.Product, opening)]))).IsSuccess);
        var command = Transfer(seed, quantity);
        var result = await database.Send(command);
        Assert.True(result.IsSuccess, string.Join("; ", result.Messages));
        Assert.Equal(opening - quantity, await database.Quantity(seed.A, seed.Product));
        Assert.Equal(quantity, await database.Quantity(seed.B, seed.Product));
        var entries = await database.Movements(command.TransferId);
        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry => Assert.Equal(InventoryMovementType.WarehouseTransfer, entry.MovementType));
        Assert.Single(entries.Select(entry => entry.SourceLineId).Distinct());
        Assert.Equal(2, entries.Select(entry => entry.OperationId).Distinct().Count());
        Assert.Equal(0, entries.Sum(entry => entry.QuantityDelta));
        foreach (var warehouse in new[] { seed.A, seed.B })
        {
            var history = await database.Send(new GetStockHistoryQuery(warehouse, seed.Product));
            var row = Assert.Single(history.Data!.Items, row => row.MovementType == InventoryMovementType.WarehouseTransfer);
            Assert.Equal(command.TransferId, row.TransferId);
            Assert.False(string.IsNullOrWhiteSpace(row.RelatedWarehouseTitle));
            Assert.Equal(warehouse == seed.A ? -quantity : quantity, row.QuantityDelta);
            Assert.Equal(command.Description, row.Description);
        }
    }

    [Fact]
    public async Task MultipleProducts_AreMovedTogether_AndRetryDoesNotDuplicate()
    {
        var seed = await database.Seed();
        var second = await database.Seed();
        var command = Transfer(seed, 3) with { Items = [new(seed.Product, 3), new(second.Product, 7)] };
        Assert.True((await database.Send(command)).IsSuccess);
        Assert.True((await database.Send(command)).IsSuccess);
        Assert.Equal(-3, await database.Quantity(seed.A, seed.Product));
        Assert.Equal(3, await database.Quantity(seed.B, seed.Product));
        Assert.Equal(-7, await database.Quantity(seed.A, second.Product));
        Assert.Equal(7, await database.Quantity(seed.B, second.Product));
        Assert.Equal(4, (await database.Movements(command.TransferId)).Count);
        Assert.False((await database.Send(command with { Items = [new(seed.Product, 9)] })).IsSuccess);
        Assert.Equal(-3, await database.Quantity(seed.A, seed.Product));
        Assert.Equal(4, (await database.Movements(command.TransferId)).Count);
    }

    [Theory]
    [InlineData("product")]
    [InlineData("source")]
    [InlineData("destination")]
    public async Task InvalidReference_LeavesNeitherMovementsNorBalances(string missing)
    {
        var seed = await database.Seed();
        var command = Transfer(seed, 2);
        command = missing switch
        {
            "product" => command with { Items = [new(seed.Product, 2), new(Guid.NewGuid(), 3)] },
            "source" => command with { SourceWarehouseId = Guid.NewGuid() },
            _ => command with { DestinationWarehouseId = Guid.NewGuid() }
        };
        Assert.False((await database.Send(command)).IsSuccess);
        Assert.Empty(await database.Movements(command.TransferId));
        Assert.Equal(0, await database.Quantity(seed.A, seed.Product));
        Assert.Equal(0, await database.Quantity(seed.B, seed.Product));
        Assert.False(await database.Read(db => db.WarehouseStockBalances.AnyAsync(balance => balance.ProductId == seed.Product)));
    }

    [Theory]
    [InlineData("same")]
    [InlineData("zero")]
    [InlineData("negative")]
    [InlineData("precision")]
    [InlineData("duplicate")]
    [InlineData("empty")]
    public async Task InvalidInput_IsRejectedBeforeStockChanges(string invalid)
    {
        var seed = await database.Seed();
        var command = Transfer(seed, 2);
        command = invalid switch
        {
            "same" => command with { DestinationWarehouseId = seed.A },
            "zero" => command with { Items = [new(seed.Product, 0)] },
            "negative" => command with { Items = [new(seed.Product, -1)] },
            "precision" => command with { Items = [new(seed.Product, 0.0001m)] },
            "duplicate" => command with { Items = [new(seed.Product, 2), new(seed.Product, 3)] },
            _ => command with { Items = [] }
        };
        await Assert.ThrowsAsync<ValidationException>(() => database.Send(command));
        Assert.Empty(await database.Movements(command.TransferId));
    }

    [Fact]
    public async Task ConcurrentTransfers_PreserveBothBalancesAndTotalQuantity()
    {
        var seed = await database.Seed();
        await database.Send(new RegisterOpeningBalancesCommand(seed.A, [new(seed.Product, 20)]));
        // Distinct requests are both eventually accepted; deadlock victims retry with their original identifier.
        var first = Transfer(seed, 4);
        var second = Transfer(seed, 7) with { SourceWarehouseId = seed.B, DestinationWarehouseId = seed.A };
        async Task Execute(TransferWarehouseStockCommand command)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    var result = await database.Send(command);
                    Assert.True(result.IsSuccess, string.Join("; ", result.Messages));
                    return;
                }
                catch (Exception error) when (attempt < 3 && IsConflict(error)) { }
            }
        }
        await Task.WhenAll(Execute(first), Execute(second));
        Assert.Equal(23, await database.Quantity(seed.A, seed.Product));
        Assert.Equal(-3, await database.Quantity(seed.B, seed.Product));
        Assert.Equal(2, (await database.Movements(first.TransferId)).Count);
        Assert.Equal(2, (await database.Movements(second.TransferId)).Count);
    }

    private static bool IsConflict(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
            if (current is DbUpdateConcurrencyException or Microsoft.Data.SqlClient.SqlException { Number: 1205 }) return true;
        return false;
    }
}
