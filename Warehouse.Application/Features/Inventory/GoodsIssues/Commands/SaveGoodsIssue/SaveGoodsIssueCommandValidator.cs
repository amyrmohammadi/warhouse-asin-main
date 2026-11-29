using FluentValidation;

namespace Warehouse.Application.Features.Inventory.GoodsIssues.Commands.SaveGoodsIssue;

internal sealed class SaveGoodsIssueCommandValidator : AbstractValidator<SaveGoodsIssueCommand>
{
    public SaveGoodsIssueCommandValidator()
    {
        RuleFor(command => command.IssueNumber)
            .NotEmpty().WithMessage("وارد کردن کد یا شماره خروج الزامی است.")
            .MaximumLength(100).WithMessage("کد یا شماره خروج نباید بیشتر از ۱۰۰ نویسه باشد.");
        RuleFor(command => command.IssuedAtUtc)
            .NotEmpty().WithMessage("وارد کردن تاریخ خروج الزامی است.");
        RuleFor(command => command.Description)
            .MaximumLength(1000).WithMessage("توضیحات کلی نباید بیشتر از ۱۰۰۰ نویسه باشد.");
        RuleFor(command => command)
            .Must(command => command.IssuerId.HasValue || !string.IsNullOrWhiteSpace(command.IssuerFullName))
            .WithMessage("انتخاب یا وارد کردن خارج‌کننده الزامی است.");
        RuleFor(command => command.Items)
            .NotEmpty().WithMessage("حداقل یک ردیف کالا باید ثبت شود.")
            .Must(items => items.Count <= 100).WithMessage("در هر سند حداکثر ۱۰۰ ردیف قابل ثبت است.");
        RuleForEach(command => command.Items).ChildRules(item =>
        {
            item.RuleFor(value => value.Id).NotEqual(Guid.Empty).When(value => value.Id.HasValue);
            item.RuleFor(value => value.WarehouseId)
                .NotEmpty().NotEqual(Guid.Empty).WithMessage("انتخاب انبار برای هر ردیف خروج الزامی است.");
            item.RuleFor(value => value.ProductCode)
                .NotEmpty().WithMessage("وارد کردن یا انتخاب کد کالا الزامی است.")
                .MaximumLength(100).WithMessage("کد کالا نباید بیشتر از ۱۰۰ نویسه باشد.");
            item.RuleFor(value => value.ProductTitle)
                .NotEmpty().When(value => !value.ProductId.HasValue)
                .WithMessage("وارد کردن عنوان کالای جدید الزامی است.")
                .MaximumLength(256).WithMessage("عنوان کالا نباید بیشتر از ۲۵۶ نویسه باشد.");
            item.RuleFor(value => value.UnitOfMeasureId)
                .NotEmpty().When(value => !value.ProductId.HasValue)
                .WithMessage("انتخاب واحد کالای جدید الزامی است.");
            item.RuleFor(value => value.Quantity)
                .GreaterThan(0).WithMessage("تعداد کالا باید بزرگ‌تر از صفر باشد.");
            item.RuleFor(value => value.AssetNumber).MaximumLength(100);
            item.RuleFor(value => value)
                .Must(value => value.DestinationId.HasValue || !string.IsNullOrWhiteSpace(value.DestinationTitle))
                .WithMessage("انتخاب یا وارد کردن مقصد الزامی است.");
            item.RuleFor(value => value.DestinationTitle).MaximumLength(200);
            item.RuleFor(value => value.ExitReason)
                .IsInEnum().WithMessage("علت خروج انتخاب‌شده معتبر نیست.");
            item.RuleFor(value => value.Description).MaximumLength(1000);
            item.RuleFor(value => value.DeliveringUnit)
                .MaximumLength(200);
        });
        RuleForEach(command => command.Items)
            .Must((command, item) => !item.ReturnAtUtc.HasValue ||
                Warehouse.Domain.Entities.Invoice.GetReceiptDate(item.ReturnAtUtc.Value) >=
                Warehouse.Domain.Entities.Invoice.GetReceiptDate(command.IssuedAtUtc))
            .WithMessage("تاریخ عودت نمی‌تواند قبل از تاریخ خروج باشد.");
        RuleFor(command => command.Items)
            .Must(items => items.Where(item => item.Id.HasValue).Select(item => item.Id).Distinct().Count() ==
                           items.Count(item => item.Id.HasValue)).WithMessage("ردیف تکراری در سند خروج وجود دارد.");
    }
}
