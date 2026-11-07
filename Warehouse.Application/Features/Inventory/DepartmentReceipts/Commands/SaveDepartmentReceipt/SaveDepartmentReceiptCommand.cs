using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Concurrency;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Application.Features.Inventory.DepartmentDocuments;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentReceipts.Commands.SaveDepartmentReceipt;

public sealed record SaveDepartmentReceiptCommand(Guid? Id, string DocumentNumber, DateTimeOffset Date,
    Guid WarehouseId, Guid DepartmentId, Guid? DelivererPersonId, IReadOnlyCollection<SaveDepartmentDocumentItem> Items,
    string? Description = null, Guid? ConcurrencyStamp = null) : IRequest<Result<DepartmentReceiptSummary>>;

internal sealed class SaveDepartmentReceiptValidator : AbstractValidator<SaveDepartmentReceiptCommand>
{
    public SaveDepartmentReceiptValidator()
    {
        RuleFor(command => command.Id).Must(id => id is null || id != Guid.Empty).WithMessage("شناسه سند معتبر نیست.");
        RuleFor(command => command.DocumentNumber).NotEmpty().WithMessage("شماره سند الزامی است.").MaximumLength(100);
        RuleFor(command => command.Date).NotEmpty().WithMessage("تاریخ سند الزامی است.");
        RuleFor(command => command.WarehouseId).NotEmpty().WithMessage("انبار را انتخاب کنید.");
        RuleFor(command => command.DepartmentId).NotEmpty().WithMessage("واحد را انتخاب کنید.");
        RuleFor(command => command.DelivererPersonId).Must(id => id is null || id != Guid.Empty).WithMessage("شخص انتخاب‌شده معتبر نیست.");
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

internal sealed class SaveDepartmentReceiptHandler(IUnitOfWork<Guid> unitOfWork, IInventoryMovementService inventory)
    : IRequestHandler<SaveDepartmentReceiptCommand, Result<DepartmentReceiptSummary>>
{
    public async Task<Result<DepartmentReceiptSummary>> Handle(SaveDepartmentReceiptCommand request, CancellationToken token)
    {
        await unitOfWork.BeginSerializableTransaction(token);
        var committed = false;
        try
        {
            var documents = unitOfWork.Repository<DepartmentReceipt>();
            var itemRepository = unitOfWork.Repository<DepartmentReceiptItem>();
            DepartmentReceipt? document = null;
            if (request.Id.HasValue)
            {
                document = await documents.GetByIdAsync(request.Id.Value, token);
                if (document is null) return Result<DepartmentReceiptSummary>.Error("سند برگشت از واحد پیدا نشد.");
                if (request.ConcurrencyStamp != document.ConcurrencyStamp)
                    return Result<DepartmentReceiptSummary>.Error(ConcurrencyMessages.Conflict);
            }
            var number = request.DocumentNumber.Trim();
            if (await documents.CountAsync(documents.Entities.Where(value => value.DocumentNumber == number && value.Id != request.Id), token) > 0)
                return Result<DepartmentReceiptSummary>.Error("شماره سند برگشت از واحد قبلاً ثبت شده است.");
            var references = await DepartmentDocumentReferences.ValidateAsync(unitOfWork, request.WarehouseId,
                request.DepartmentId, request.DelivererPersonId, request.Items, token);
            if (!references.IsSuccess) return Result<DepartmentReceiptSummary>.Error(references.Messages);

            var oldItems = new List<DepartmentReceiptItem>();
            if (document is not null)
            {
                var stored = await itemRepository.ToListAsync(itemRepository.Entities.Where(item => item.DepartmentReceiptId == document.Id), token);
                // Load tracked children: EF relationship fixup populates the aggregate's backing collection.
                foreach (var item in stored)
                    oldItems.Add((await itemRepository.GetByIdAsync(item.Id, token))!);
                if (request.Items.Any(item => item.Id.HasValue && oldItems.All(old => old.Id != item.Id.Value)))
                    return Result<DepartmentReceiptSummary>.Error("ردیف انتخاب‌شده متعلق به این سند نیست؛ اطلاعات را تازه‌سازی کنید.");
                document.Update(number, request.Date, request.WarehouseId, request.DepartmentId, request.DelivererPersonId, request.Description);
                var retainedIds = request.Items.Where(item => item.Id.HasValue).Select(item => item.Id!.Value).ToHashSet();
                foreach (var removed in oldItems.Where(item => !retainedIds.Contains(item.Id)))
                {
                    document.RemoveItem(removed.Id);
                    await itemRepository.DeleteAsync(removed, token);
                }
            }
            else
            {
                document = new DepartmentReceipt(number, request.Date, request.WarehouseId, request.DepartmentId,
                    request.DelivererPersonId, request.Description);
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
            var stock = await inventory.SynchronizeDepartmentReceiptAsync(document.Id, document.WarehouseId, document.Items, token);
            if (!stock.IsSuccess) return Result<DepartmentReceiptSummary>.Error(stock.Messages);
            if (request.Id.HasValue && !document.TryAdvanceConcurrencyStamp(request.ConcurrencyStamp!.Value))
                return Result<DepartmentReceiptSummary>.Error(ConcurrencyMessages.Conflict);
            if (request.Id.HasValue) await documents.UpdateAsync(document, token);
            await unitOfWork.SaveAsync(token);
            var summary = (await documents.ToListAsync(documents.Entities.Where(value => value.Id == document.Id).ToSummary(), token)).Single();
            await unitOfWork.CommitTransaction(token);
            committed = true;
            return Result<DepartmentReceiptSummary>.Success(summary, "سند برگشت از واحد با موفقیت ذخیره شد.");
        }
        catch (InvalidOperationException error)
        {
            return Result<DepartmentReceiptSummary>.Error(error.Message);
        }
        finally
        {
            if (!committed) await unitOfWork.RollBackTransaction(CancellationToken.None);
        }
    }
}
