using Warehouse.Application.Common.Models.Inventory;

namespace Warehouse.Server.Contracts.Inventory;

public sealed record SaveDepartmentDocumentRequest(string DocumentNumber, DateTimeOffset Date,
    Guid WarehouseId, Guid DepartmentId, Guid? PersonId, IReadOnlyCollection<SaveDepartmentDocumentItem> Items,
    string? Description = null, Guid? ConcurrencyStamp = null);
