using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentDeliveries.Queries.GetDepartmentDeliveryById;

public sealed record GetDepartmentDeliveryByIdQuery(Guid Id) : IRequest<Result<DepartmentDeliverySummary>>;

internal sealed class GetDepartmentDeliveryByIdValidator : AbstractValidator<GetDepartmentDeliveryByIdQuery>
{
    public GetDepartmentDeliveryByIdValidator() => RuleFor(query => query.Id).NotEmpty();
}

internal sealed class GetDepartmentDeliveryByIdHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetDepartmentDeliveryByIdQuery, Result<DepartmentDeliverySummary>>
{
    public async Task<Result<DepartmentDeliverySummary>> Handle(GetDepartmentDeliveryByIdQuery request, CancellationToken token)
    {
        var repository = unitOfWork.Repository<DepartmentDelivery>();
        var summary = (await repository.ToListAsync(repository.Entities.Where(document => document.Id == request.Id).ToSummary(), token)).FirstOrDefault();
        return summary is null ? Result<DepartmentDeliverySummary>.Error("سند تحویل به واحد پیدا نشد.")
            : Result<DepartmentDeliverySummary>.Success(summary);
    }
}
