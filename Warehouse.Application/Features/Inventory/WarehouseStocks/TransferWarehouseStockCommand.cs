using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;

namespace Warehouse.Application.Features.Inventory.WarehouseStocks;

public sealed record TransferWarehouseStockCommand(Guid TransferId, Guid SourceWarehouseId,
    Guid DestinationWarehouseId, IReadOnlyCollection<WarehouseTransferItem> Items, string? Description = null)
    : IRequest<Result>;

internal sealed class TransferWarehouseStockValidator : AbstractValidator<TransferWarehouseStockCommand>
{
    public TransferWarehouseStockValidator()
    {
        RuleFor(command => command.TransferId).NotEmpty().WithMessage("شناسه انتقال معتبر نیست؛ فرم را دوباره باز کنید.");
        RuleFor(command => command.SourceWarehouseId).NotEmpty().WithMessage("انبار مبدأ را انتخاب کنید.");
        RuleFor(command => command.DestinationWarehouseId).NotEmpty().WithMessage("انبار مقصد را انتخاب کنید.")
            .NotEqual(command => command.SourceWarehouseId).WithMessage("انبار مبدأ و مقصد باید متفاوت باشند.");
        RuleFor(command => command.Description).MaximumLength(1000).WithMessage("توضیحات حداکثر ۱۰۰۰ نویسه باشد.");
        RuleFor(command => command.Items).Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("حداقل یک کالا برای انتقال انتخاب کنید.")
            .Must(items => items.Count <= 100).WithMessage("در هر انتقال حداکثر ۱۰۰ کالا ثبت کنید.")
            .Must(items => items.All(item => item is not null)).WithMessage("ردیف کالا معتبر نیست.")
            .Must(items => items.Select(item => item.ProductId).Distinct().Count() == items.Count)
            .WithMessage("هر کالا را فقط یک‌بار در انتقال انتخاب کنید.");
        RuleForEach(command => command.Items).ChildRules(item =>
        {
            item.RuleFor(value => value.ProductId).NotEmpty().WithMessage("کالا را از فهرست انتخاب کنید.");
            item.RuleFor(value => value.Quantity).GreaterThan(0).LessThanOrEqualTo(999999999999999.999m)
                .WithMessage("تعداد انتقال باید مثبت و کمتر از ۱۰۰۰ تریلیون باشد.")
                .PrecisionScale(18, 3, true).WithMessage("تعداد انتقال حداکثر دارای ۳ رقم اعشار باشد.");
        });
    }
}

internal sealed class TransferWarehouseStockHandler(IUnitOfWork<Guid> unitOfWork, IInventoryMovementService inventory)
    : IRequestHandler<TransferWarehouseStockCommand, Result>
{
    public async Task<Result> Handle(TransferWarehouseStockCommand request, CancellationToken token)
    {
        await unitOfWork.BeginSerializableTransaction(token);
        try
        {
            var result = await inventory.TransferBetweenWarehousesAsync(request.TransferId, request.SourceWarehouseId,
                request.DestinationWarehouseId, request.Items, request.Description, token);
            if (!result.IsSuccess)
            {
                await unitOfWork.RollBackTransaction(CancellationToken.None);
                return result;
            }
            await unitOfWork.SaveAsync(token);
            await unitOfWork.CommitTransaction(token);
            return result;
        }
        catch
        {
            await unitOfWork.RollBackTransaction(CancellationToken.None);
            throw;
        }
    }
}
