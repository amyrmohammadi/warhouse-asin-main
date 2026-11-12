using FluentValidation;
using Warehouse.Application.Common.Concurrency;
using Warehouse.Application.Features.Inventory.DepartmentDocuments;

namespace Warehouse.Application.Features.Inventory.DepartmentReceipts.Commands.SaveDepartmentReceipt;

internal sealed class SaveDepartmentReceiptValidator : AbstractValidator<SaveDepartmentReceiptCommand>
{
    public SaveDepartmentReceiptValidator()
    {
        RuleFor(command => command.Id).Must(id => id is null || id != Guid.Empty).WithMessage("شناسه سند معتبر نیست.");
        RuleFor(command => command.DocumentNumber).MaximumLength(100)
            .NotEmpty().When(command => command.Id.HasValue).WithMessage("شماره سند الزامی است.");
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