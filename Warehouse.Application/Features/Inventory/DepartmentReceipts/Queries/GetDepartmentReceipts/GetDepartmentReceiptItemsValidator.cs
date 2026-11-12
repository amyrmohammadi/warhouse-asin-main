using FluentValidation;

namespace Warehouse.Application.Features.Inventory.DepartmentReceipts.Queries.GetDepartmentReceipts;

internal sealed class GetDepartmentReceiptItemsValidator : AbstractValidator<GetDepartmentReceiptItemsQuery>
{
    public GetDepartmentReceiptItemsValidator()
    {
        RuleFor(query => query.PageNumber).InclusiveBetween(1, 1000000);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
        RuleFor(query => query.Search).MaximumLength(256);
        RuleFor(query => query.WarehouseId).Must(id => id is null || id != Guid.Empty);
        RuleFor(query => query.DepartmentId).Must(id => id is null || id != Guid.Empty);
        RuleFor(query => query.DelivererPersonId).Must(id => id is null || id != Guid.Empty);
        RuleFor(query => query).Must(query => !query.DateFrom.HasValue || !query.DateTo.HasValue || query.DateFrom <= query.DateTo)
            .WithMessage("ابتدای بازه تاریخ نباید بعد از انتهای آن باشد.");
    }
}