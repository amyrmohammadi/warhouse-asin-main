using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentReceipts.Queries.GetDepartmentReceiptById;

public sealed record GetDepartmentReceiptByIdQuery(Guid Id) : IRequest<Result<DepartmentReceiptSummary>>;

internal sealed class GetDepartmentReceiptByIdValidator : AbstractValidator<GetDepartmentReceiptByIdQuery>
{
    public GetDepartmentReceiptByIdValidator() => RuleFor(query => query.Id).NotEmpty();
}

internal sealed class GetDepartmentReceiptByIdHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetDepartmentReceiptByIdQuery, Result<DepartmentReceiptSummary>>
{
    public async Task<Result<DepartmentReceiptSummary>> Handle(GetDepartmentReceiptByIdQuery request, CancellationToken token)
    {
        var repository = unitOfWork.Repository<DepartmentReceipt>();
        var summary = (await repository.ToListAsync(repository.Entities.Where(document => document.Id == request.Id).ToSummary(), token)).FirstOrDefault();
        return summary is null ? Result<DepartmentReceiptSummary>.Error("سند برگشت از واحد پیدا نشد.")
            : Result<DepartmentReceiptSummary>.Success(summary);
    }
}
