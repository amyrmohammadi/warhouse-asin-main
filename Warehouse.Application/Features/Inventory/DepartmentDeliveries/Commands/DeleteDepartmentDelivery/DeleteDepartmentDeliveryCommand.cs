using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Concurrency;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentDeliveries.Commands.DeleteDepartmentDelivery;

public sealed record DeleteDepartmentDeliveryCommand(Guid Id, Guid ConcurrencyStamp) : IRequest<Result>;

internal sealed class DeleteDepartmentDeliveryValidator : AbstractValidator<DeleteDepartmentDeliveryCommand>
{
    public DeleteDepartmentDeliveryValidator()
    {
        RuleFor(command => command.Id).NotEmpty();
        RuleFor(command => command.ConcurrencyStamp).NotEmpty().WithMessage(ConcurrencyMessages.Conflict);
    }
}

internal sealed class DeleteDepartmentDeliveryHandler(IUnitOfWork<Guid> unitOfWork, IInventoryMovementService inventory)
    : IRequestHandler<DeleteDepartmentDeliveryCommand, Result>
{
    public async Task<Result> Handle(DeleteDepartmentDeliveryCommand request, CancellationToken token)
    {
        await unitOfWork.BeginSerializableTransaction(token);
        var committed = false;
        try
        {
            var repository = unitOfWork.Repository<DepartmentDelivery>();
            var document = await repository.GetByIdAsync(request.Id, token);
            if (document is null) return Result.Error("سند تحویل به واحد پیدا نشد.");
            if (document.ConcurrencyStamp != request.ConcurrencyStamp) return Result.Error(ConcurrencyMessages.Conflict);
            var stock = await inventory.SynchronizeDepartmentDeliveryAsync(document.Id, document.WarehouseId, [], token);
            if (!stock.IsSuccess) return stock;
            if (!document.TryAdvanceConcurrencyStamp(request.ConcurrencyStamp)) return Result.Error(ConcurrencyMessages.Conflict);
            var items = unitOfWork.Repository<DepartmentDeliveryItem>();
            var children = await items.ToListAsync(items.Entities.Where(item => item.DepartmentDeliveryId == document.Id), token);
            foreach (var child in children)
            {
                var tracked = (await items.GetByIdAsync(child.Id, token))!;
                await items.DeleteAsync(tracked, token);
            }
            await repository.DeleteAsync(document, token);
            await unitOfWork.SaveAsync(token);
            await unitOfWork.CommitTransaction(token);
            committed = true;
            return Result.Success("سند تحویل به واحد حذف و اثر موجودی آن اصلاح شد.");
        }
        finally
        {
            if (!committed) await unitOfWork.RollBackTransaction(CancellationToken.None);
        }
    }
}
