using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Warehouse.Domain.Entities;
using Warehouse.Infrastructure.Persistence;
using Warehouse.IntegrationTests.Infrastructure;

namespace Warehouse.IntegrationTests.Inventory;

public sealed class DepartmentDocumentsApiTests
{
    [Theory]
    [InlineData("department-deliveries", -1)]
    [InlineData("department-receipts", 1)]
    public async Task HttpLifecycle_UsesPermissionsConcurrencyAndRealInventory(string slug, int sign)
    {
        using var factory = new FullStackWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        Guid aId, bId, productId, departmentId, personId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var a = new StorageWarehouse("A", null); var b = new StorageWarehouse("B", null);
            var department = new Department("Production", null); var person = new Person("Person", "");
            var unit = new UnitOfMeasure("Unit", null); var product = new Product("Product", "P", unit.Id, null);
            db.AddRange(a, b, department, person, unit, product); await db.SaveChangesAsync();
            aId = a.Id; bId = b.Id; departmentId = department.Id; personId = person.Id; productId = product.Id;
        }
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var login = await client.PostAsJsonAsync("/endpoint/auth/login", new { email = FullStackWebApplicationFactory.AdminEmail, password = FullStackWebApplicationFactory.AdminPassword });
        await Status(login, HttpStatusCode.OK);
        using var loginJson = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginJson.RootElement.GetProperty("data").GetProperty("accessToken").GetString());
        var root = "/endpoint/inventory/" + slug;
        await Status(await client.GetAsync(root + "/options"), HttpStatusCode.OK);
        object Body(Guid warehouse, decimal quantity, Guid? stamp = null, Guid? lineId = null) => new
        {
            documentNumber = "DOC-API", date = DateTimeOffset.UtcNow, warehouseId = warehouse, departmentId, personId,
            concurrencyStamp = stamp, description = "doc", items = new[] { new { id = lineId, productId, quantity, assetNumber = "A1", description = "row" } }
        };
        using var create = await client.PostAsJsonAsync(root, Body(aId, 5));
        await Status(create, HttpStatusCode.Created);
        using var createdJson = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var created = createdJson.RootElement.GetProperty("data");
        var id = created.GetProperty("id").GetGuid(); var stamp = created.GetProperty("concurrencyStamp").GetGuid();
        var line = created.GetProperty("items")[0].GetProperty("id").GetGuid();
        Assert.Equal(personId, created.GetProperty(sign < 0 ? "receiverPersonId" : "delivererPersonId").GetGuid());
        await Status(await client.GetAsync(root + "/items?search=DOC-API&pageSize=10"), HttpStatusCode.OK);
        await Status(await client.GetAsync(root + "/metrics"), HttpStatusCode.OK);
        using var update = await client.PutAsJsonAsync(root + "/" + id, Body(bId, 3, stamp, line));
        await Status(update, HttpStatusCode.OK);
        using var updatedJson = JsonDocument.Parse(await update.Content.ReadAsStringAsync());
        var updatedStamp = updatedJson.RootElement.GetProperty("data").GetProperty("concurrencyStamp").GetGuid();
        await Status(await client.PutAsJsonAsync(root + "/" + id, Body(aId, 20, stamp, line)), HttpStatusCode.Conflict);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(0, await db.WarehouseStockBalances.Where(balance => balance.WarehouseId == aId && balance.ProductId == productId).Select(balance => balance.Quantity).SingleAsync());
            Assert.Equal(sign * 3, await db.WarehouseStockBalances.Where(balance => balance.WarehouseId == bId && balance.ProductId == productId).Select(balance => balance.Quantity).SingleAsync());
        }
        await Status(await client.DeleteAsync($"{root}/{id}?concurrencyStamp={stamp}"), HttpStatusCode.Conflict);
        await Status(await client.DeleteAsync($"{root}/{id}?concurrencyStamp={updatedStamp}"), HttpStatusCode.OK);
        await Status(await client.GetAsync(root + "/" + id), HttpStatusCode.NotFound);
    }
    private static async Task Status(HttpResponseMessage response, HttpStatusCode status) =>
        Assert.True(response.StatusCode == status, $"Expected {status}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
}
