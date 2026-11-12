using Warehouse.Application.Common.Models.MasterData;
using Warehouse.Domain.Enums;

namespace Warehouse.Application.Common.Models.Inventory;

public sealed record SaveDepartmentDocumentItem(Guid ProductId, decimal Quantity,GoodsIssueExitReason reason,
    string? AssetNumber = null, string? Description = null, Guid? Id = null);

public sealed class DepartmentDocumentItemSummary
{
    public Guid Id { get; init; }
    public Guid ProductId { get; init; }
    public string ProductTitle { get; init; } = string.Empty;
    public string ProductCode { get; init; } = string.Empty;
    public string UnitOfMeasureTitle { get; init; } = string.Empty;
    public decimal Quantity { get; init; }
    public string? AssetNumber { get; init; }
    public string? Description { get; init; }
    public GoodsIssueExitReason Reason { get; init; }
}

public abstract class DepartmentDocumentSummary
{
    public Guid Id { get; init; }
    public Guid ConcurrencyStamp { get; init; }
    public string DocumentNumber { get; init; } = string.Empty;
    public DateTimeOffset Date { get; init; }
    public Guid WarehouseId { get; init; }
    public string WarehouseTitle { get; init; } = string.Empty;
    public Guid DepartmentId { get; init; }
    public string DepartmentTitle { get; init; } = string.Empty;
    public string? Description { get; init; }
    public IReadOnlyCollection<DepartmentDocumentItemSummary> Items { get; init; } = [];
}

public sealed class DepartmentDeliverySummary : DepartmentDocumentSummary
{
    public Guid? ReceiverPersonId { get; init; }
    public string? ReceiverPersonFullName { get; init; }
}

public sealed class DepartmentReceiptSummary : DepartmentDocumentSummary
{
    public Guid? DelivererPersonId { get; init; }
    public string? DelivererPersonFullName { get; init; }
}

public sealed record DepartmentDocumentList<T>(IReadOnlyList<T> Items, int TotalCount,
    int FilteredCount, int PageNumber, int PageSize);

public sealed class DepartmentDocumentOptions
{
    public IReadOnlyList<TitledMasterDataSummary> Warehouses { get; init; } = [];
    public IReadOnlyList<TitledMasterDataSummary> Departments { get; init; } = [];
    public IReadOnlyList<PersonSummary> People { get; init; } = [];
}

public sealed record DepartmentDocumentItemRow(Guid Id, Guid DocumentId, Guid ConcurrencyStamp,
    string DocumentNumber, DateTimeOffset Date, Guid WarehouseId, string WarehouseTitle, Guid DepartmentId, string DepartmentTitle,
    Guid? PersonId, string? PersonFullName, Guid ProductId, string ProductTitle, string ProductCode, string UnitOfMeasureTitle,
    decimal Quantity, string? AssetNumber, string? Description, string? DocumentDescription,GoodsIssueExitReason? Reason=null);
public sealed record DepartmentDocumentMetrics(int TodayDocumentCount, int TodayItemCount, int CreatedDocumentCount, int CreatedItemCount);
