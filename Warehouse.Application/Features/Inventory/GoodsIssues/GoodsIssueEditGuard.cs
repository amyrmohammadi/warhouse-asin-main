using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.GoodsIssues;

internal static class GoodsIssueEditGuard
{
    public static async Task<bool> CanSynchronizeReturnAsync(
        IUnitOfWork<Guid> unitOfWork, GoodsIssueItem item, CancellationToken token)
    {
        var issue = await unitOfWork.Repository<GoodsIssue>().GetByIdAsync(item.GoodsIssueId, token);
        if (issue is null) return false;
        // Receipt-driven return tracking remains allowed after finalization.
        return issue.TryAdvanceConcurrencyStamp(issue.ConcurrencyStamp);
    }
}
