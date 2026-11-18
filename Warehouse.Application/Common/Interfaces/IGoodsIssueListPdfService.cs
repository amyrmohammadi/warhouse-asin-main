using Warehouse.Application.Common.Models.Inventory;

namespace Warehouse.Application.Common.Interfaces;

public interface IGoodsIssueListPdfService
{
    Task<byte[]> GenerateItemsAsync(IReadOnlyList<GoodsIssueItemRowSummary> items,
        IReadOnlyList<string> columns, CancellationToken cancellationToken = default);

    Task<byte[]> GenerateIssuesAsync(IReadOnlyList<GoodsIssueSummary> issues,
        IReadOnlyList<string> columns, CancellationToken cancellationToken = default);
}
