using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Filtering;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentDeliveries.Queries.GetDepartmentDeliveries;

public sealed record GetDepartmentDeliveriesQuery : DataTableParameters, IRequest<Result<DepartmentDocumentList<DepartmentDeliverySummary>>>
{
    public Guid? WarehouseId { get; init; }
    public Guid? DepartmentId { get; init; }
    public Guid? ReceiverPersonId { get; init; }
    public DateTimeOffset? DateFrom { get; init; }
    public DateTimeOffset? DateTo { get; init; }
}

internal sealed class GetDepartmentDeliveriesValidator : AbstractValidator<GetDepartmentDeliveriesQuery>
{
    public GetDepartmentDeliveriesValidator()
    {
        RuleFor(query => query.PageNumber).InclusiveBetween(1, 1000000);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
        RuleFor(query => query.Search).MaximumLength(256);
        RuleFor(query => query.WarehouseId).Must(id => id is null || id != Guid.Empty);
        RuleFor(query => query.DepartmentId).Must(id => id is null || id != Guid.Empty);
        RuleFor(query => query.ReceiverPersonId).Must(id => id is null || id != Guid.Empty);
        RuleFor(query => query).Must(query => !query.DateFrom.HasValue || !query.DateTo.HasValue || query.DateFrom <= query.DateTo)
            .WithMessage("ابتدای بازه تاریخ نباید بعد از انتهای آن باشد.");
    }
}

internal sealed class GetDepartmentDeliveriesHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetDepartmentDeliveriesQuery, Result<DepartmentDocumentList<DepartmentDeliverySummary>>>
{
    public async Task<Result<DepartmentDocumentList<DepartmentDeliverySummary>>> Handle(GetDepartmentDeliveriesQuery request, CancellationToken token)
    {
        var repository = unitOfWork.Repository<DepartmentDelivery>();
        var query = repository.Entities;
        var total = await repository.CountAsync(query, token);
        if (request.WarehouseId.HasValue) query = query.Where(document => document.WarehouseId == request.WarehouseId);
        if (request.DepartmentId.HasValue) query = query.Where(document => document.DepartmentId == request.DepartmentId);
        if (request.ReceiverPersonId.HasValue) query = query.Where(document => document.ReceiverPersonId == request.ReceiverPersonId);
        if (request.DateFrom.HasValue) query = query.Where(document => document.Date >= request.DateFrom);
        if (request.DateTo.HasValue) query = query.Where(document => document.Date <= request.DateTo);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            query = query.Where(document => document.DocumentNumber.Contains(search) ||
                (document.Description != null && document.Description.Contains(search)) ||
                (document.Department != null && document.Department.Title.Contains(search)) ||
                (document.Warehouse != null && document.Warehouse.Title.Contains(search)) ||
                (document.ReceiverPerson != null && document.ReceiverPerson.FullName.Contains(search)) ||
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
        return Result<DepartmentDocumentList<DepartmentDeliverySummary>>.Success(new(summaries, total, filtered, request.PageNumber, request.PageSize));
    }
}
