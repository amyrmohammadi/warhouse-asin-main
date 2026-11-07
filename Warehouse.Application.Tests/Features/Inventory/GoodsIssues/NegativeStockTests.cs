using Warehouse.Application.Features.Inventory;
using Warehouse.Domain.Entities;
using Warehouse.Domain.Policies;

namespace Warehouse.Application.Tests.Features.Inventory.GoodsIssues;

public sealed class NegativeStockTests
{
    [Theory]
    [InlineData(true, -5, true)]
    [InlineData(false, -5, false)]
    [InlineData(false, 0, true)]
    [InlineData(false, 5, true)]
    public void PolicyControlsNegativeBalances(bool allowNegative, int quantity, bool allowed)
    {
        var policy = new StockQuantityPolicy(allowNegative);
        Assert.Equal(allowed, policy.Allows(quantity));
        if (allowed) policy.EnsureAllowed(quantity);
        else Assert.Throws<InvalidOperationException>(() => policy.EnsureAllowed(quantity));
    }

    [Fact]
    public void BalanceSupportsNegativeQuantity_AndReceiptsReduceTheShortage()
    {
        var balance = new WarehouseStockBalance(Guid.NewGuid(), Guid.NewGuid(), -5);
        balance.ApplyDelta(3);
        Assert.Equal(-2, balance.Quantity);
        balance.ApplyDelta(4);
        Assert.Equal(2, balance.Quantity);
    }

    [Fact]
    public async Task MissingBalance_StartsAtZero_AndIssueCreatesNegativeBalance()
    {
        await using var context = new ApplicationTestContext();
        var issue = new GoodsIssue("OUT", DateTimeOffset.UtcNow, null, Guid.NewGuid());
        var warehouse = Guid.NewGuid();
        var product = Guid.NewGuid();
        var item = issue.AddItem(product, "P", 5, null, null, null, null, null, null, 0);
        item.SetWarehouse(warehouse);
        var balances = new List<WarehouseStockBalance>();
        var history = new List<StockMovement>();
        GoodsIssueInventoryTestData.Register(context, balances);
        GoodsIssueInventoryTestData.Register(context, history);
        var inventory = new InventoryMovementService(context.UnitOfWork, TimeProvider.System);
        Assert.True((await inventory.SynchronizeGoodsIssueAsync(issue.Id, [item], default)).IsSuccess);
        Assert.Equal(-5, Assert.Single(balances).Quantity);
        Assert.Equal(-5, Assert.Single(history).QuantityDelta);
        Assert.True((await inventory.SynchronizeGoodsIssueAsync(issue.Id, [item], default)).IsSuccess);
        Assert.Single(history);
        Assert.Equal(-5, balances.Single().Quantity);
        Assert.True((await inventory.SynchronizeGoodsIssueAsync(issue.Id, [], default)).IsSuccess);
        Assert.Equal(0, balances.Single().Quantity);
        Assert.Equal(0, history.Sum(movement => movement.QuantityDelta));
    }
}
