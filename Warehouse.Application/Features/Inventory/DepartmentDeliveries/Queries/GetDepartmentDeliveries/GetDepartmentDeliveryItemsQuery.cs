using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Filtering;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentDeliveries.Queries.GetDepartmentDeliveries;

public sealed record GetDepartmentDeliveryItemsQuery : DataTableParameters, IRequest<Result<DepartmentDocumentList<DepartmentDocumentItemRow>>>
{
    public Guid? WarehouseId { get; init; }
    public Guid? DepartmentId { get; init; }
    public Guid? ReceiverPersonId { get; init; }
    public DateTimeOffset? DateFrom { get; init; }
    public DateTimeOffset? DateTo { get; init; }
}

internal sealed class GetDepartmentDeliveryItemsValidator : AbstractValidator<GetDepartmentDeliveryItemsQuery>
{
    public GetDepartmentDeliveryItemsValidator()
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

internal sealed class GetDepartmentDeliveryItemsHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetDepartmentDeliveryItemsQuery, Result<DepartmentDocumentList<DepartmentDocumentItemRow>>>
{
    public async Task<Result<DepartmentDocumentList<DepartmentDocumentItemRow>>> Handle(GetDepartmentDeliveryItemsQuery request, CancellationToken token)
    {
        var repository = unitOfWork.Repository<DepartmentDeliveryItem>();
        var query = repository.Entities;
        var total = await repository.CountAsync(query, token);
        if (request.WarehouseId.HasValue) query = query.Where(item => item.DepartmentDelivery.WarehouseId == request.WarehouseId);
        if (request.DepartmentId.HasValue) query = query.Where(item => item.DepartmentDelivery.DepartmentId == request.DepartmentId);
        if (request.ReceiverPersonId.HasValue) query = query.Where(item => item.DepartmentDelivery.ReceiverPersonId == request.ReceiverPersonId);
        if (request.DateFrom.HasValue) query = query.Where(item => item.DepartmentDelivery.Date >= request.DateFrom);
        if (request.DateTo.HasValue) query = query.Where(item => item.DepartmentDelivery.Date <= request.DateTo);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            query = query.Where(item => item.Product.Title.Contains(search) || item.Product.Code.Contains(search) ||
                (item.AssetNumber != null && item.AssetNumber.Contains(search)) || (item.Description != null && item.Description.Contains(search)) ||
                item.DepartmentDelivery.DocumentNumber.Contains(search) || item.DepartmentDelivery.Warehouse.Title.Contains(search) ||
                item.DepartmentDelivery.Department.Title.Contains(search) ||
                (item.DepartmentDelivery.Description != null && item.DepartmentDelivery.Description.Contains(search)) ||
                (item.DepartmentDelivery.ReceiverPerson != null && item.DepartmentDelivery.ReceiverPerson.FullName.Contains(search)));
        }
        var filtered = await repository.CountAsync(query, token);
        query = (request.SortBy?.ToLowerInvariant(), request.SortDescending) switch
        {
            ("documentnumber", false) => query.OrderBy(item => item.DepartmentDelivery.DocumentNumber).ThenBy(item => item.Id),
            ("documentnumber", true) => query.OrderByDescending(item => item.DepartmentDelivery.DocumentNumber).ThenBy(item => item.Id),
            ("productcode", false) => query.OrderBy(item => item.Product.Code).ThenBy(item => item.Id),
            ("productcode", true) => query.OrderByDescending(item => item.Product.Code).ThenBy(item => item.Id),
            ("quantity", false) => query.OrderBy(item => item.Quantity).ThenBy(item => item.Id),
            ("quantity", true) => query.OrderByDescending(item => item.Quantity).ThenBy(item => item.Id),
            (_, true) => query.OrderByDescending(item => item.DepartmentDelivery.Date).ThenBy(item => item.Id),
            _ => query.OrderBy(item => item.DepartmentDelivery.Date).ThenBy(item => item.Id)
        };
        var rows = await repository.ToListAsync(query.Skip((request.PageNumber - 1) * request.PageSize).Take(request.PageSize)
            .Select(item => new DepartmentDocumentItemRow(item.Id, item.DepartmentDeliveryId, item.DepartmentDelivery.ConcurrencyStamp,
                item.DepartmentDelivery.DocumentNumber, item.DepartmentDelivery.Date, item.DepartmentDelivery.WarehouseId, item.DepartmentDelivery.Warehouse.Title,
                item.DepartmentDelivery.DepartmentId, item.DepartmentDelivery.Department.Title, item.DepartmentDelivery.ReceiverPersonId,
                item.DepartmentDelivery.ReceiverPerson == null ? null : item.DepartmentDelivery.ReceiverPerson.FullName,
                item.ProductId, item.Product.Title, item.Product.Code, item.Product.UnitOfMeasure.Title,
                item.Quantity, item.AssetNumber, item.Description, item.DepartmentDelivery.Description)), token);
        return Result<DepartmentDocumentList<DepartmentDocumentItemRow>>.Success(new(rows, total, filtered, request.PageNumber, request.PageSize));
    }
}

public sealed record GetDepartmentDeliveryMetricsQuery : IRequest<Result<DepartmentDocumentMetrics>>;
internal sealed class GetDepartmentDeliveryMetricsHandler(IUnitOfWork<Guid> unitOfWork, TimeProvider clock)
    : IRequestHandler<GetDepartmentDeliveryMetricsQuery, Result<DepartmentDocumentMetrics>>
{
    public async Task<Result<DepartmentDocumentMetrics>> Handle(GetDepartmentDeliveryMetricsQuery request, CancellationToken token)
    {
        var (start, end) = InventoryTodayRange.For(clock.GetUtcNow());
        var documents = unitOfWork.Repository<DepartmentDelivery>();
        var items = unitOfWork.Repository<DepartmentDeliveryItem>();
        return Result<DepartmentDocumentMetrics>.Success(new(
            await documents.CountAsync(documents.Entities.Where(document => document.Date >= start && document.Date < end), token),
            await items.CountAsync(items.Entities.Where(item => item.DepartmentDelivery.Date >= start && item.DepartmentDelivery.Date < end), token),
            await documents.CountAsync(documents.Entities.Where(document => document.CreatedOn >= start && document.CreatedOn < end), token),
            await items.CountAsync(items.Entities.Where(item => item.CreatedOn >= start && item.CreatedOn < end), token)));
    }
}
