using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Filtering;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentReceipts.Queries.GetDepartmentReceipts;

public sealed record GetDepartmentReceiptsQuery : DataTableParameters, IRequest<Result<DepartmentDocumentList<DepartmentReceiptSummary>>>
{
    public Guid? WarehouseId { get; init; }
    public Guid? DepartmentId { get; init; }
    public Guid? DelivererPersonId { get; init; }
    public DateTimeOffset? DateFrom { get; init; }
    public DateTimeOffset? DateTo { get; init; }
}

internal sealed class GetDepartmentReceiptsValidator : AbstractValidator<GetDepartmentReceiptsQuery>
{
    public GetDepartmentReceiptsValidator()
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

internal sealed class GetDepartmentReceiptsHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetDepartmentReceiptsQuery, Result<DepartmentDocumentList<DepartmentReceiptSummary>>>
{
    public async Task<Result<DepartmentDocumentList<DepartmentReceiptSummary>>> Handle(GetDepartmentReceiptsQuery request, CancellationToken token)
    {
        var repository = unitOfWork.Repository<DepartmentReceipt>();
        var query = repository.Entities;
        var total = await repository.CountAsync(query, token);
        if (request.WarehouseId.HasValue) query = query.Where(document => document.WarehouseId == request.WarehouseId);
        if (request.DepartmentId.HasValue) query = query.Where(document => document.DepartmentId == request.DepartmentId);
        if (request.DelivererPersonId.HasValue) query = query.Where(document => document.DelivererPersonId == request.DelivererPersonId);
        if (request.DateFrom.HasValue) query = query.Where(document => document.Date >= request.DateFrom);
        if (request.DateTo.HasValue) query = query.Where(document => document.Date <= request.DateTo);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            query = query.Where(document => document.DocumentNumber.Contains(search) ||
                (document.Description != null && document.Description.Contains(search)) ||
                (document.Department != null && document.Department.Title.Contains(search)) ||
                (document.Warehouse != null && document.Warehouse.Title.Contains(search)) ||
                (document.DelivererPerson != null && document.DelivererPerson.FullName.Contains(search)) ||
                document.Items.Any(item => (item.Product != null && (item.Product.Title.Contains(search) || item.Product.Code.Contains(search))) ||
                    (item.AssetNumber != null && item.AssetNumber.Contains(search))));
        }
        var filtered = await repository.CountAsync(query, token);
        query = (request.SortBy?.Trim().ToLowerInvariant(), request.SortDescending) switch
        {
            ("documentnumber", false) => query.OrderBy(document => document.DocumentNumber).ThenBy(document => document.Id),
            ("documentnumber", true) => query.OrderByDescending(document => document.DocumentNumber).ThenBy(document => document.Id),
            (_, true) => query.OrderByDescending(document => document.Date).ThenBy(document => document.Id),
            _ => query.OrderBy(document => document.Date).ThenBy(document => document.Id)
        };
        var summaries = await repository.ToListAsync(query.Skip((request.PageNumber - 1) * request.PageSize)
            .Take(request.PageSize).ToSummary(), token);
        return Result<DepartmentDocumentList<DepartmentReceiptSummary>>.Success(new(summaries, total, filtered, request.PageNumber, request.PageSize));
    }
}
