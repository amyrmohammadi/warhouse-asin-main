using FluentValidation;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentDocuments;

internal sealed class DepartmentDocumentItemValidator : AbstractValidator<SaveDepartmentDocumentItem>
{
    public DepartmentDocumentItemValidator()
    {
        RuleFor(item => item.Id).Must(id => id is null || id != Guid.Empty).WithMessage("شناسه ردیف معتبر نیست.");
        RuleFor(item => item.ProductId).NotEmpty().WithMessage("کالا را انتخاب کنید.");
        RuleFor(item => item.Quantity).GreaterThan(0).LessThanOrEqualTo(999999999999999.999m)
            .WithMessage("تعداد باید مثبت و کمتر از ۱۰۰۰ تریلیون باشد.")
            .PrecisionScale(18, 3, true).WithMessage("تعداد حداکثر دارای ۳ رقم اعشار باشد.");
        RuleFor(item => item.AssetNumber).MaximumLength(100).WithMessage("شماره اموال حداکثر ۱۰۰ نویسه باشد.");
        RuleFor(item => item.Description).MaximumLength(1000).WithMessage("توضیحات ردیف حداکثر ۱۰۰۰ نویسه باشد.");
    }
}

internal static class DepartmentDocumentReferences
{
    public static async Task<Result> ValidateAsync(IUnitOfWork<Guid> unitOfWork, Guid warehouseId,
        Guid departmentId, Guid? personId, IReadOnlyCollection<SaveDepartmentDocumentItem> items, CancellationToken token)
    {
        var warehouses = unitOfWork.Repository<StorageWarehouse>();
        if (await warehouses.CountAsync(warehouses.Entities.Where(warehouse => warehouse.Id == warehouseId), token) != 1)
            return Result.Error("انبار انتخاب‌شده پیدا نشد.");
        var departments = unitOfWork.Repository<Department>();
        if (await departments.CountAsync(departments.Entities.Where(department => department.Id == departmentId), token) != 1)
            return Result.Error("واحد انتخاب‌شده پیدا نشد.");
        if (personId.HasValue)
        {
            var people = unitOfWork.Repository<Person>();
            if (await people.CountAsync(people.Entities.Where(person => person.Id == personId.Value), token) != 1)
                return Result.Error("شخص انتخاب‌شده پیدا نشد.");
        }
        var ids = items.Select(item => item.ProductId).Distinct().ToArray();
        var products = unitOfWork.Repository<Product>();
        if (await products.CountAsync(products.Entities.Where(product => ids.Contains(product.Id)), token) != ids.Length)
            return Result.Error("یک یا چند کالای انتخاب‌شده پیدا نشد.");
        return Result.Success();
    }
}
