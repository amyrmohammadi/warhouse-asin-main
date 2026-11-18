using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.GoodsReceipts.Queries.GetReturnableGoodsIssueItems;

public sealed record GetReturnableGoodsIssueItemsQuery(string IssueNumber, Guid? ProductId, string? ProductCode)
    : IRequest<Result<IReadOnlyList<ReturnableGoodsIssueItem>>>;

public sealed record ReturnableGoodsIssueItem(Guid Id, int RowNumber, decimal Quantity,
    string? AssetNumber, string? DeliveringUnit, string? Description);

internal sealed class GetReturnableGoodsIssueItemsQueryValidator : AbstractValidator<GetReturnableGoodsIssueItemsQuery>
{
    public GetReturnableGoodsIssueItemsQueryValidator()
    {
        RuleFor(query => query.IssueNumber).NotEmpty().MaximumLength(100);
        RuleFor(query => query.ProductCode).MaximumLength(100);
        RuleFor(query => query).Must(query => query.ProductId.HasValue || !string.IsNullOrWhiteSpace(query.ProductCode))
            .WithMessage("کالا را انتخاب کنید.");
    }
}

internal sealed class GetReturnableGoodsIssueItemsQueryHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetReturnableGoodsIssueItemsQuery, Result<IReadOnlyList<ReturnableGoodsIssueItem>>>
{
    public async Task<Result<IReadOnlyList<ReturnableGoodsIssueItem>>> Handle(
        GetReturnableGoodsIssueItemsQuery request, CancellationToken cancellationToken)
    {
        var repository = unitOfWork.Repository<GoodsIssueItem>();
        var number = request.IssueNumber.Trim();
        var code = request.ProductCode?.Trim();
        var items = await repository.ToListAsync(repository.Entities.Where(item =>
                item.GoodsIssue.IssueNumber == number && item.IsReturnable &&
                ((request.ProductId.HasValue && item.ProductId == request.ProductId) ||
                 (!request.ProductId.HasValue && item.Product != null && item.Product.Code == code) ||
                 (item.ProductId == null && code != null && item.ProductCode == code)))
            .OrderBy(item => item.SortOrder).ThenBy(item => item.Id)
            .Select(item => new ReturnableGoodsIssueItem(item.Id, item.SortOrder + 1,
                item.Quantity, item.AssetNumber, item.DeliveringUnit, item.Description)), cancellationToken);
        return Result<IReadOnlyList<ReturnableGoodsIssueItem>>.Success(items);
    }
}
