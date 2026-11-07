using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Filtering;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentReceipts.Queries.GetDepartmentReceipts;

public sealed record GetDepartmentReceiptItemsQuery : DataTableParameters, IRequest<Result<DepartmentDocumentList<DepartmentDocumentItemRow>>>
{
    public Guid? WarehouseId { get; init; }
    public Guid? DepartmentId { get; init; }
    public Guid? DelivererPersonId { get; init; }
    public DateTimeOffset? DateFrom { get; init; }
    public DateTimeOffset? DateTo { get; init; }
}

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

internal sealed class GetDepartmentReceiptItemsHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetDepartmentReceiptItemsQuery, Result<DepartmentDocumentList<DepartmentDocumentItemRow>>>
{
    public async Task<Result<DepartmentDocumentList<DepartmentDocumentItemRow>>> Handle(GetDepartmentReceiptItemsQuery request, CancellationToken token)
    {
        var repository = unitOfWork.Repository<DepartmentReceiptItem>();
        var query = repository.Entities;
        var total = await repository.CountAsync(query, token);
        if (request.WarehouseId.HasValue) query = query.Where(item => item.DepartmentReceipt.WarehouseId == request.WarehouseId);
        if (request.DepartmentId.HasValue) query = query.Where(item => item.DepartmentReceipt.DepartmentId == request.DepartmentId);
        if (request.DelivererPersonId.HasValue) query = query.Where(item => item.DepartmentReceipt.DelivererPersonId == request.DelivererPersonId);
        if (request.DateFrom.HasValue) query = query.Where(item => item.DepartmentReceipt.Date >= request.DateFrom);
        if (request.DateTo.HasValue) query = query.Where(item => item.DepartmentReceipt.Date <= request.DateTo);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            query = query.Where(item => item.Product.Title.Contains(search) || item.Product.Code.Contains(search) ||
                (item.AssetNumber != null && item.AssetNumber.Contains(search)) || (item.Description != null && item.Description.Contains(search)) ||
                item.DepartmentReceipt.DocumentNumber.Contains(search) || item.DepartmentReceipt.Warehouse.Title.Contains(search) ||
                item.DepartmentReceipt.Department.Title.Contains(search) ||
                (item.DepartmentReceipt.Description != null && item.DepartmentReceipt.Description.Contains(search)) ||
                (item.DepartmentReceipt.DelivererPerson != null && item.DepartmentReceipt.DelivererPerson.FullName.Contains(search)));
        }
        var filtered = await repository.CountAsync(query, token);
        query = (request.SortBy?.ToLowerInvariant(), request.SortDescending) switch
        {
            ("documentnumber", false) => query.OrderBy(item => item.DepartmentReceipt.DocumentNumber).ThenBy(item => item.Id),
            ("documentnumber", true) => query.OrderByDescending(item => item.DepartmentReceipt.DocumentNumber).ThenBy(item => item.Id),
            ("productcode", false) => query.OrderBy(item => item.Product.Code).ThenBy(item => item.Id),
            ("productcode", true) => query.OrderByDescending(item => item.Product.Code).ThenBy(item => item.Id),
            ("quantity", false) => query.OrderBy(item => item.Quantity).ThenBy(item => item.Id),
            ("quantity", true) => query.OrderByDescending(item => item.Quantity).ThenBy(item => item.Id),
            (_, true) => query.OrderByDescending(item => item.DepartmentReceipt.Date).ThenBy(item => item.Id),
            _ => query.OrderBy(item => item.DepartmentReceipt.Date).ThenBy(item => item.Id)
        };
        var rows = await repository.ToListAsync(query.Skip((request.PageNumber - 1) * request.PageSize).Take(request.PageSize)
            .Select(item => new DepartmentDocumentItemRow(item.Id, item.DepartmentReceiptId, item.DepartmentReceipt.ConcurrencyStamp,
                item.DepartmentReceipt.DocumentNumber, item.DepartmentReceipt.Date, item.DepartmentReceipt.WarehouseId, item.DepartmentReceipt.Warehouse.Title,
                item.DepartmentReceipt.DepartmentId, item.DepartmentReceipt.Department.Title, item.DepartmentReceipt.DelivererPersonId,
                item.DepartmentReceipt.DelivererPerson == null ? null : item.DepartmentReceipt.DelivererPerson.FullName,
                item.ProductId, item.Product.Title, item.Product.Code, item.Product.UnitOfMeasure.Title,
                item.Quantity, item.AssetNumber, item.Description, item.DepartmentReceipt.Description)), token);
        return Result<DepartmentDocumentList<DepartmentDocumentItemRow>>.Success(new(rows, total, filtered, request.PageNumber, request.PageSize));
    }
}

public sealed record GetDepartmentReceiptMetricsQuery : IRequest<Result<DepartmentDocumentMetrics>>;
internal sealed class GetDepartmentReceiptMetricsHandler(IUnitOfWork<Guid> unitOfWork, TimeProvider clock)
    : IRequestHandler<GetDepartmentReceiptMetricsQuery, Result<DepartmentDocumentMetrics>>
{
    public async Task<Result<DepartmentDocumentMetrics>> Handle(GetDepartmentReceiptMetricsQuery request, CancellationToken token)
    {
        var (start, end) = InventoryTodayRange.For(clock.GetUtcNow());
        var documents = unitOfWork.Repository<DepartmentReceipt>();
        var items = unitOfWork.Repository<DepartmentReceiptItem>();
        return Result<DepartmentDocumentMetrics>.Success(new(
            await documents.CountAsync(documents.Entities.Where(document => document.Date >= start && document.Date < end), token),
            await items.CountAsync(items.Entities.Where(item => item.DepartmentReceipt.Date >= start && item.DepartmentReceipt.Date < end), token),
            await documents.CountAsync(documents.Entities.Where(document => document.CreatedOn >= start && document.CreatedOn < end), token),
            await items.CountAsync(items.Entities.Where(item => item.CreatedOn >= start && item.CreatedOn < end), token)));
    }
}
