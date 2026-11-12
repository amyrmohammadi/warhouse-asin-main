using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Features.Inventory.DepartmentDocuments;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentDeliveries.Queries.GetNextDepartmentDeliveryNumber;

public sealed record GetNextDepartmentDeliveryNumberQuery : IRequest<Result<string>>;

internal sealed class GetNextDepartmentDeliveryNumberQueryHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetNextDepartmentDeliveryNumberQuery, Result<string>>
{
    public async Task<Result<string>> Handle(GetNextDepartmentDeliveryNumberQuery request, CancellationToken cancellationToken)
    {
        var repository = unitOfWork.Repository<DepartmentDelivery>();
        var numbers = await repository.ToListAsync(
            repository.Entities.Select(document => document.DocumentNumber), cancellationToken);
        return Result<string>.Success(NextDepartmentDocumentNumber.Compute(numbers));
    }
}
