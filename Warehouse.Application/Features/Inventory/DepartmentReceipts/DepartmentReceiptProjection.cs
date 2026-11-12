using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentReceipts;

internal static class DepartmentReceiptProjection
{
    public static IQueryable<DepartmentReceiptSummary> ToSummary(this IQueryable<DepartmentReceipt> query) =>
        query.Select(document => new DepartmentReceiptSummary
        {
            Id = document.Id,
            ConcurrencyStamp = document.ConcurrencyStamp,
            DocumentNumber = document.DocumentNumber,
            Date = document.Date,
            WarehouseId = document.WarehouseId,
            WarehouseTitle = document.Warehouse == null ? string.Empty : document.Warehouse.Title,
            DepartmentId = document.DepartmentId,
            DepartmentTitle = document.Department == null ? string.Empty : document.Department.Title,
            DelivererPersonId = document.DelivererPersonId,
            DelivererPersonFullName = document.DelivererPerson == null ? null : document.DelivererPerson.FullName,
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
                Description = item.Description,
                Reason =  item.Reason,
            }).ToArray()
        });
}
