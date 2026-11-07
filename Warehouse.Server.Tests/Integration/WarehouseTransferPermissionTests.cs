using System.Net;
using System.Net.Http.Json;
using NSubstitute;
using Warehouse.Application.Common.Authorization;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Features.Inventory.WarehouseStocks;

namespace Warehouse.Server.Tests.Integration;

public sealed class WarehouseTransferPermissionTests
{
    [Theory]
    [InlineData(PermissionPolicyNames.Inventory.WarehouseStockView)]
    [InlineData(PermissionPolicyNames.Inventory.WarehouseOpeningBalanceManage)]
    [InlineData(PermissionPolicyNames.Inventory.WarehouseInventoryAdjustmentManage)]
    public async Task OtherInventoryPermissions_DoNotGrantTransfer(string permission)
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.UserHeader, "true");
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.PermissionsHeader, permission);
        var response = await client.PostAsJsonAsync("/endpoint/inventory/warehouse-transfers", Command());
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(factory.Sender.ReceivedCalls());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransferPermission_MapsRequestAndReturnsResult(bool success)
    {
        await using var factory = new TestWebApplicationFactory();
        factory.Sender.Send(Arg.Any<TransferWarehouseStockCommand>(), Arg.Any<CancellationToken>())
            .Returns(success ? Result.Success() : Result.Error("انبار مقصد پیدا نشد."));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.UserHeader, "true");
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.PermissionsHeader, PermissionPolicyNames.Inventory.WarehouseTransferManage);
        var command = Command();
        var response = await client.PostAsJsonAsync("/endpoint/inventory/warehouse-transfers", command);
        Assert.Equal(success ? HttpStatusCode.OK : HttpStatusCode.BadRequest, response.StatusCode);
        await factory.Sender.Received(1).Send(Arg.Is<TransferWarehouseStockCommand>(request =>
            request.TransferId == command.TransferId && request.SourceWarehouseId == command.SourceWarehouseId &&
            request.DestinationWarehouseId == command.DestinationWarehouseId && request.Items.Single().Quantity == 3),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TransferPermission_CanLoadWarehouseOptions()
    {
        await using var factory = new TestWebApplicationFactory();
        factory.Sender.Send(Arg.Any<GetStockWarehouseOptionsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<WarehouseStockOption>>.Success([]));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.UserHeader, "true");
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.PermissionsHeader, PermissionPolicyNames.Inventory.WarehouseTransferManage);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/endpoint/inventory/warehouse-transfers/options")).StatusCode);
    }

    [Fact]
    public async Task TransferPermission_CanSelectExistingProductsWithoutOtherInventoryPermissions()
    {
        await using var factory = new TestWebApplicationFactory();
        factory.Sender.Send(Arg.Any<Warehouse.Application.Features.MasterData.Products.Queries.SearchProducts.SearchProductsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyCollection<Warehouse.Application.Common.Models.MasterData.ProductSummary>>.Success([]));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.UserHeader, "true");
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.PermissionsHeader, PermissionPolicyNames.Inventory.WarehouseTransferManage);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/endpoint/master-data/products/lookup?search=product")).StatusCode);
    }

    private static TransferWarehouseStockCommand Command() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        [new(Guid.NewGuid(), 3)], "انتقال");
}
