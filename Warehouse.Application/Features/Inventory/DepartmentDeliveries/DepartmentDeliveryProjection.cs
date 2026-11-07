using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentDeliveries;

internal static class DepartmentDeliveryProjection
{
    public static IQueryable<DepartmentDeliverySummary> ToSummary(this IQueryable<DepartmentDelivery> query) =>
        query.Select(document => new DepartmentDeliverySummary
        {
            Id = document.Id,
            ConcurrencyStamp = document.ConcurrencyStamp,
            DocumentNumber = document.DocumentNumber,
            Date = document.Date,
            WarehouseId = document.WarehouseId,
            WarehouseTitle = document.Warehouse == null ? string.Empty : document.Warehouse.Title,
            DepartmentId = document.DepartmentId,
            DepartmentTitle = document.Department == null ? string.Empty : document.Department.Title,
            ReceiverPersonId = document.ReceiverPersonId,
            ReceiverPersonFullName = document.ReceiverPerson == null ? null : document.ReceiverPerson.FullName,
            Description = document.Description,
            Items = document.Items.OrderBy(item => item.Id).Select(item => new DepartmentDocumentItemSummary
            {
                Id = item.Id,
                ProductId = item.ProductId,
                ProductTitle = item.Product == null ? string.Empty : item.Product.Title,
                ProductCode = item.Product == null ? string.Empty : item.Product.Code,
                UnitOfMeasureTitle = item.Product == null ? string.Empty : item.Product.UnitOfMeasure.Title,
                Quantity = item.Quantity,
                AssetNumber = item.AssetNumber,
                Description = item.Description
            }).ToArray()
        });
}
