using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Concurrency;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Application.Features.Inventory.DepartmentDocuments;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentDeliveries.Commands.SaveDepartmentDelivery;

public sealed record SaveDepartmentDeliveryCommand(Guid? Id, string DocumentNumber, DateTimeOffset Date,
    Guid WarehouseId, Guid DepartmentId, Guid? ReceiverPersonId, IReadOnlyCollection<SaveDepartmentDocumentItem> Items,
    string? Description = null, Guid? ConcurrencyStamp = null) : IRequest<Result<DepartmentDeliverySummary>>;

internal sealed class SaveDepartmentDeliveryValidator : AbstractValidator<SaveDepartmentDeliveryCommand>
{
    public SaveDepartmentDeliveryValidator()
    {
        RuleFor(command => command.Id).Must(id => id is null || id != Guid.Empty).WithMessage("شناسه سند معتبر نیست.");
        RuleFor(command => command.DocumentNumber).MaximumLength(100)
            .NotEmpty().When(command => command.Id.HasValue).WithMessage("شماره سند الزامی است.");
        RuleFor(command => command.Date).NotEmpty().WithMessage("تاریخ سند الزامی است.");
        RuleFor(command => command.WarehouseId).NotEmpty().WithMessage("انبار را انتخاب کنید.");
        RuleFor(command => command.DepartmentId).NotEmpty().WithMessage("واحد را انتخاب کنید.");
        RuleFor(command => command.ReceiverPersonId).Must(id => id is null || id != Guid.Empty).WithMessage("شخص انتخاب‌شده معتبر نیست.");
        RuleFor(command => command.Description).MaximumLength(1000);
        RuleFor(command => command.ConcurrencyStamp).NotEmpty().When(command => command.Id.HasValue)
            .WithMessage(ConcurrencyMessages.Conflict);
        RuleFor(command => command.Items).Cascade(CascadeMode.Stop).NotEmpty().WithMessage("حداقل یک ردیف کالا اضافه کنید.")
            .Must(items => items.Count <= 100).WithMessage("در هر سند حداکثر ۱۰۰ ردیف ثبت کنید.")
            .Must(items => items.All(item => item is not null)).WithMessage("ردیف کالا معتبر نیست.")
            .Must(items => items.Where(item => item.Id.HasValue).Select(item => item.Id).Distinct().Count() == items.Count(item => item.Id.HasValue))
            .WithMessage("شناسه ردیف تکراری در سند وجود دارد.")
            .Must((command, items) => command.Id.HasValue || items.All(item => !item.Id.HasValue))
            .WithMessage("ردیف سند جدید نباید شناسه قبلی داشته باشد.");
        RuleForEach(command => command.Items).SetValidator(new DepartmentDocumentItemValidator());
    }
}

internal sealed class SaveDepartmentDeliveryHandler(IUnitOfWork<Guid> unitOfWork, IInventoryMovementService inventory)
    : IRequestHandler<SaveDepartmentDeliveryCommand, Result<DepartmentDeliverySummary>>
{
    public async Task<Result<DepartmentDeliverySummary>> Handle(SaveDepartmentDeliveryCommand request, CancellationToken token)
    {
        await unitOfWork.BeginSerializableTransaction(token);
        var committed = false;
        try
        {
            var documents = unitOfWork.Repository<DepartmentDelivery>();
            var itemRepository = unitOfWork.Repository<DepartmentDeliveryItem>();
            DepartmentDelivery? document = null;
            if (request.Id.HasValue)
            {
                document = await documents.GetByIdAsync(request.Id.Value, token);
                if (document is null) return Result<DepartmentDeliverySummary>.Error("سند تحویل به واحد پیدا نشد.");
                if (request.ConcurrencyStamp != document.ConcurrencyStamp)
                    return Result<DepartmentDeliverySummary>.Error(ConcurrencyMessages.Conflict);
            }
            var number = request.DocumentNumber.Trim();
            if (!request.Id.HasValue && number.Length == 0)
            {
                // شمارهٔ سند برای ثبت جدید به‌صورت خودکار تولید می‌شود، نه از ورودی کاربر.
                var existing = await documents.ToListAsync(documents.Entities.Select(value => value.DocumentNumber), token);
                number = NextDepartmentDocumentNumber.Compute(existing);
            }
            if (await documents.CountAsync(documents.Entities.Where(value => value.DocumentNumber == number && value.Id != request.Id), token) > 0)
                return Result<DepartmentDeliverySummary>.Error("شماره سند تحویل به واحد قبلاً ثبت شده است.");
            var references = await DepartmentDocumentReferences.ValidateAsync(unitOfWork, request.WarehouseId,
                request.DepartmentId, request.ReceiverPersonId, request.Items, token);
            if (!references.IsSuccess) return Result<DepartmentDeliverySummary>.Error(references.Messages);

            var oldItems = new List<DepartmentDeliveryItem>();
            if (document is not null)
            {
                var stored = await itemRepository.ToListAsync(itemRepository.Entities.Where(item => item.DepartmentDeliveryId == document.Id), token);
                // Load tracked children: EF relationship fixup populates the aggregate's backing collection.
                foreach (var item in stored)
                    oldItems.Add((await itemRepository.GetByIdAsync(item.Id, token))!);
                if (request.Items.Any(item => item.Id.HasValue && oldItems.All(old => old.Id != item.Id.Value)))
                    return Result<DepartmentDeliverySummary>.Error("ردیف انتخاب‌شده متعلق به این سند نیست؛ اطلاعات را تازه‌سازی کنید.");
                document.Update(number, request.Date, request.WarehouseId, request.DepartmentId, request.ReceiverPersonId, request.Description);
                var retainedIds = request.Items.Where(item => item.Id.HasValue).Select(item => item.Id!.Value).ToHashSet();
                foreach (var removed in oldItems.Where(item => !retainedIds.Contains(item.Id)))
                {
                    document.RemoveItem(removed.Id);
                    await itemRepository.DeleteAsync(removed, token);
                }
            }
            else
            {
                document = new DepartmentDelivery(number, request.Date, request.WarehouseId, request.DepartmentId,
                    request.ReceiverPersonId, request.Description);
                await documents.AddAsync(document, token);
            }

            foreach (var item in request.Items)
            {
                if (item.Id.HasValue)
                {
                    document.UpdateItem(item.Id.Value, item.ProductId, item.Quantity, item.AssetNumber, item.Description);
                    await itemRepository.UpdateAsync(oldItems.Single(old => old.Id == item.Id.Value), token);
                }
                else
                    await itemRepository.AddAsync(document.AddItem(item.ProductId, item.Quantity, item.AssetNumber, item.Description), token);
            }
            var stock = await inventory.SynchronizeDepartmentDeliveryAsync(document.Id, document.WarehouseId, document.Items, token);
            if (!stock.IsSuccess) return Result<DepartmentDeliverySummary>.Error(stock.Messages);
            if (request.Id.HasValue && !document.TryAdvanceConcurrencyStamp(request.ConcurrencyStamp!.Value))
                return Result<DepartmentDeliverySummary>.Error(ConcurrencyMessages.Conflict);
            if (request.Id.HasValue) await documents.UpdateAsync(document, token);
            await unitOfWork.SaveAsync(token);
            var summary = (await documents.ToListAsync(documents.Entities.Where(value => value.Id == document.Id).ToSummary(), token)).Single();
            await unitOfWork.CommitTransaction(token);
            committed = true;
            return Result<DepartmentDeliverySummary>.Success(summary, "سند تحویل به واحد با موفقیت ذخیره شد.");
        }
        catch (InvalidOperationException error)
        {
            return Result<DepartmentDeliverySummary>.Error(error.Message);
        }
        finally
        {
            if (!committed) await unitOfWork.RollBackTransaction(CancellationToken.None);
        }
    }
}
