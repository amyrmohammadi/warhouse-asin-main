using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Application.Features.Inventory.DepartmentDocuments;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Commands.SaveDepartmentDelivery;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Commands.DeleteDepartmentDelivery;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Queries.GetDepartmentDeliveries;
using Warehouse.Application.Features.Inventory.DepartmentReceipts.Commands.SaveDepartmentReceipt;
using Warehouse.Application.Features.Inventory.DepartmentReceipts.Commands.DeleteDepartmentReceipt;
using Warehouse.Application.Features.Inventory.DepartmentReceipts.Queries.GetDepartmentReceipts;
using Warehouse.Application.Features.MasterData.Departments;

namespace Warehouse.IntegrationTests.Persistence;

public sealed class DepartmentDocumentPersistenceTests(ReceiptInventoryDatabase database) : IClassFixture<ReceiptInventoryDatabase>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RealPersistence_TracksChildrenEditsWarehouseProductAndDeletion(bool receipt)
    {
        var seed = await database.Seed();
        var second = await database.Seed();
        var number = Guid.NewGuid().ToString();
        var department = (await database.Send(new SaveDepartmentCommand(null, "Unit-" + number, null))).Data!;
        var options = (await database.Send(new GetDepartmentDocumentOptionsQuery())).Data!;
        Assert.Contains(options.Departments, value => value.Id == department.Id);
        async Task<(Result Result, DepartmentDocumentSummary? Document)> Save(Guid? id, Guid? stamp, Guid warehouse, Guid product, decimal quantity, Guid? line = null)
        {
            if (receipt)
            {
                var result = await database.Send(new SaveDepartmentReceiptCommand(id, number, ReceiptInventoryDatabase.Now,
                    warehouse, department.Id, seed.Person, [new(product, quantity, "ASSET", "row", line)], "document", stamp));
                return (result, result.Data);
            }
            else
            {
                var result = await database.Send(new SaveDepartmentDeliveryCommand(id, number, ReceiptInventoryDatabase.Now,
                    warehouse, department.Id, seed.Person, [new(product, quantity, "ASSET", "row", line)], "document", stamp));
                return (result, result.Data);
            }
        }
        var created = await Save(null, null, seed.A, seed.Product, 5);
        Assert.True(created.Result.IsSuccess, string.Join("; ", created.Result.Messages));
        var document = created.Document!;
        var line = Assert.Single(document.Items);
        var original = Assert.Single(await database.Movements(document.Id));
        var sign = receipt ? 1 : -1;
        Assert.Equal(sign * 5, await database.Quantity(seed.A, seed.Product));
        var edited = await Save(document.Id, document.ConcurrencyStamp, seed.A, seed.Product, 8, line.Id);
        Assert.True(edited.Result.IsSuccess, string.Join("; ", edited.Result.Messages));
        Assert.Equal(line.Id, Assert.Single(edited.Document!.Items).Id);
        Assert.Equal(sign * 8, await database.Quantity(seed.A, seed.Product));
        var moved = await Save(document.Id, edited.Document.ConcurrencyStamp, seed.B, second.Product, 3, line.Id);
        Assert.True(moved.Result.IsSuccess, string.Join("; ", moved.Result.Messages));
        Assert.Equal(second.ProductTitle, Assert.Single(moved.Document!.Items).ProductTitle);
        Assert.Equal(0, await database.Quantity(seed.A, seed.Product));
        Assert.Equal(sign * 3, await database.Quantity(seed.B, second.Product));
        Assert.False((await Save(document.Id, document.ConcurrencyStamp, seed.A, seed.Product, 10, line.Id)).Result.IsSuccess);
        DepartmentDocumentList<DepartmentDocumentItemRow> rows;
        if (receipt) rows = (await database.Send(new GetDepartmentReceiptItemsQuery { Search = number, WarehouseId = seed.B, DepartmentId = department.Id })).Data!;
        else rows = (await database.Send(new GetDepartmentDeliveryItemsQuery { Search = number, WarehouseId = seed.B, DepartmentId = department.Id })).Data!;
        Assert.Equal(1, rows.FilteredCount);
        Assert.Equal(seed.PersonTitle, Assert.Single(rows.Items).PersonFullName);
        Assert.False((await database.Send(new DeleteDepartmentCommand(department.Id))).IsSuccess);
        Result deleted = receipt
            ? await database.Send(new DeleteDepartmentReceiptCommand(document.Id, moved.Document.ConcurrencyStamp))
            : await database.Send(new DeleteDepartmentDeliveryCommand(document.Id, moved.Document.ConcurrencyStamp));
        Assert.True(deleted.IsSuccess, string.Join("; ", deleted.Messages));
        Assert.Equal(0, await database.Quantity(seed.B, second.Product));
        var ledger = await database.Movements(document.Id);
        Assert.Equal(0, ledger.Sum(entry => entry.QuantityDelta));
        Assert.Contains(ledger, entry => entry.Id == original.Id && entry.QuantityDelta == sign * 5);
        Assert.True((await database.Send(new DeleteDepartmentCommand(department.Id))).IsSuccess);
    }
}
