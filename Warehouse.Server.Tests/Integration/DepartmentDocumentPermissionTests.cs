using System.Net;
using System.Net.Http.Json;
using NSubstitute;
using Warehouse.Application.Common.Authorization;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Commands.SaveDepartmentDelivery;
using Warehouse.Application.Features.Inventory.DepartmentReceipts.Commands.SaveDepartmentReceipt;

namespace Warehouse.Server.Tests.Integration;

public sealed class DepartmentDocumentPermissionTests
{
    [Theory]
    [InlineData("department-deliveries", "GET", "")]
    [InlineData("department-deliveries", "GET", "/items")]
    [InlineData("department-deliveries", "GET", "/options")]
    [InlineData("department-deliveries", "GET", "/metrics")]
    [InlineData("department-deliveries", "POST", "")]
    [InlineData("department-deliveries", "PUT", "/11111111-1111-1111-1111-111111111111")]
    [InlineData("department-deliveries", "DELETE", "/11111111-1111-1111-1111-111111111111")]
    [InlineData("department-receipts", "GET", "")]
    [InlineData("department-receipts", "GET", "/items")]
    [InlineData("department-receipts", "GET", "/options")]
    [InlineData("department-receipts", "GET", "/metrics")]
    [InlineData("department-receipts", "POST", "")]
    [InlineData("department-receipts", "PUT", "/11111111-1111-1111-1111-111111111111")]
    [InlineData("department-receipts", "DELETE", "/11111111-1111-1111-1111-111111111111")]
    public async Task UnrelatedPermissions_CannotUseEndpoints(string slug, string method, string suffix)
    {
        await using var factory = new TestWebApplicationFactory(); using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.UserHeader, "true");
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.PermissionsHeader, PermissionPolicyNames.Inventory.GoodsReceiptsInitialEntry);
        using var request = new HttpRequestMessage(new HttpMethod(method), "/endpoint/inventory/" + slug + suffix);
        if (method is "POST" or "PUT") request.Content = JsonContent.Create(new { documentNumber = "D", items = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(request)).StatusCode);
        Assert.Empty(factory.Sender.ReceivedCalls());
    }
    [Theory]
    [InlineData("department-deliveries", PermissionPolicyNames.Inventory.DepartmentDeliveriesRead)]
    [InlineData("department-receipts", PermissionPolicyNames.Inventory.DepartmentReceiptsRead)]
    public async Task ReadPermission_DoesNotAllowWriting(string slug, string permission)
    {
        await using var factory = new TestWebApplicationFactory(); using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.UserHeader, "true");
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.PermissionsHeader, permission);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/endpoint/inventory/" + slug, new { documentNumber = "D", items = Array.Empty<object>() })).StatusCode);
        Assert.Empty(factory.Sender.ReceivedCalls());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Update_PreservesRouteIdPersonAndRetainedLine(bool receipt)
    {
        await using var factory = new TestWebApplicationFactory();
        factory.Sender.Send(Arg.Any<SaveDepartmentDeliveryCommand>(), Arg.Any<CancellationToken>()).Returns(Result<DepartmentDeliverySummary>.Success(new()));
        factory.Sender.Send(Arg.Any<SaveDepartmentReceiptCommand>(), Arg.Any<CancellationToken>()).Returns(Result<DepartmentReceiptSummary>.Success(new()));
        using var client = factory.CreateClient(); var id = Guid.NewGuid(); var person = Guid.NewGuid(); var line = Guid.NewGuid();
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.UserHeader, "true");
        client.DefaultRequestHeaders.Add(TestAuthenticationDefaults.PermissionsHeader, receipt ? PermissionPolicyNames.Inventory.DepartmentReceiptsUpdate : PermissionPolicyNames.Inventory.DepartmentDeliveriesUpdate);
        var response = await client.PutAsJsonAsync($"/endpoint/inventory/{(receipt ? "department-receipts" : "department-deliveries")}/{id}", new
        { documentNumber = "D", date = DateTimeOffset.UtcNow, warehouseId = Guid.NewGuid(), departmentId = Guid.NewGuid(), personId = person,
            concurrencyStamp = Guid.NewGuid(), items = new[] { new { id = line, productId = Guid.NewGuid(), quantity = 1 } } });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        if (receipt) await factory.Sender.Received(1).Send(Arg.Is<SaveDepartmentReceiptCommand>(command => command.Id == id && command.DelivererPersonId == person && command.Items.Single().Id == line), Arg.Any<CancellationToken>());
        else await factory.Sender.Received(1).Send(Arg.Is<SaveDepartmentDeliveryCommand>(command => command.Id == id && command.ReceiverPersonId == person && command.Items.Single().Id == line), Arg.Any<CancellationToken>());
    }
}
