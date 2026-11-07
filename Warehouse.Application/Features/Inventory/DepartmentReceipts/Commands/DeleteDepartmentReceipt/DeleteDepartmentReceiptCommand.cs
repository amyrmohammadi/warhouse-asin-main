using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Concurrency;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentReceipts.Commands.DeleteDepartmentReceipt;

public sealed record DeleteDepartmentReceiptCommand(Guid Id, Guid ConcurrencyStamp) : IRequest<Result>;

internal sealed class DeleteDepartmentReceiptValidator : AbstractValidator<DeleteDepartmentReceiptCommand>
{
    public DeleteDepartmentReceiptValidator()
    {
        RuleFor(command => command.Id).NotEmpty();
        RuleFor(command => command.ConcurrencyStamp).NotEmpty().WithMessage(ConcurrencyMessages.Conflict);
    }
}

internal sealed class DeleteDepartmentReceiptHandler(IUnitOfWork<Guid> unitOfWork, IInventoryMovementService inventory)
    : IRequestHandler<DeleteDepartmentReceiptCommand, Result>
{
    public async Task<Result> Handle(DeleteDepartmentReceiptCommand request, CancellationToken token)
    {
        await unitOfWork.BeginSerializableTransaction(token);
        var committed = false;
        try
        {
            var repository = unitOfWork.Repository<DepartmentReceipt>();
            var document = await repository.GetByIdAsync(request.Id, token);
            if (document is null) return Result.Error("سند برگشت از واحد پیدا نشد.");
            if (document.ConcurrencyStamp != request.ConcurrencyStamp) return Result.Error(ConcurrencyMessages.Conflict);
            var stock = await inventory.SynchronizeDepartmentReceiptAsync(document.Id, document.WarehouseId, [], token);
            if (!stock.IsSuccess) return stock;
            if (!document.TryAdvanceConcurrencyStamp(request.ConcurrencyStamp)) return Result.Error(ConcurrencyMessages.Conflict);
            var items = unitOfWork.Repository<DepartmentReceiptItem>();
            var children = await items.ToListAsync(items.Entities.Where(item => item.DepartmentReceiptId == document.Id), token);
            foreach (var child in children)
            {
                var tracked = (await items.GetByIdAsync(child.Id, token))!;
                await items.DeleteAsync(tracked, token);
            }
            await repository.DeleteAsync(document, token);
            await unitOfWork.SaveAsync(token);
            await unitOfWork.CommitTransaction(token);
            committed = true;
            return Result.Success("سند برگشت از واحد حذف و اثر موجودی آن اصلاح شد.");
        }
        finally
        {
            if (!committed) await unitOfWork.RollBackTransaction(CancellationToken.None);
        }
    }
}
