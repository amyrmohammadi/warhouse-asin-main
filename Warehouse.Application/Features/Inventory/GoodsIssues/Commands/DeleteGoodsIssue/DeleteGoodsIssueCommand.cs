using Warehouse.Application.Common.Interfaces;
using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.GoodsIssues.Commands.DeleteGoodsIssue;

public sealed record DeleteGoodsIssueCommand(Guid Id) : IRequest<Result>;

internal sealed class DeleteGoodsIssueCommandHandler(IUnitOfWork<Guid> unitOfWork, IInventoryMovementService inventory)
    : IRequestHandler<DeleteGoodsIssueCommand, Result>
{
    public async Task<Result> Handle(DeleteGoodsIssueCommand request, CancellationToken cancellationToken)
    {
        var repository = unitOfWork.Repository<GoodsIssue>();
        var issue = await repository.GetByIdAsync(request.Id, cancellationToken);
        if (issue is null) return Result.Error("سند خروج کالا پیدا نشد.");
        if (issue.IsFinalized) return Result.Error("سند خروج تأیید نهایی شده است؛ ابتدا آن را از تأیید نهایی خارج کنید.");
        await unitOfWork.BeginSerializableTransaction(cancellationToken);
        try
        {
            var inventoryResult = await inventory.SynchronizeGoodsIssueAsync(issue.Id, [], cancellationToken);
            if (!inventoryResult.IsSuccess)
            {
                await unitOfWork.RollBackTransaction(CancellationToken.None);
                return inventoryResult;
            }
            var receipts = unitOfWork.Repository<GoodsReceiptItem>();
            var linked = await receipts.ToListAsync(receipts.Entities.Where(item =>
                item.GoodsIssueItem != null && item.GoodsIssueItem.GoodsIssueId == issue.Id), cancellationToken);
            foreach (var item in linked)
            {
                var trackedReceipt = (await receipts.GetByIdAsync(item.Id, cancellationToken))!;
                trackedReceipt.SetGoodsIssueItem(null);
            }
            await repository.DeleteAsync(issue, cancellationToken);
            await unitOfWork.SaveAsync(cancellationToken);
            await unitOfWork.CommitTransaction(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollBackTransaction(cancellationToken);
            throw;
        }
        return Result.Success();
    }
}
