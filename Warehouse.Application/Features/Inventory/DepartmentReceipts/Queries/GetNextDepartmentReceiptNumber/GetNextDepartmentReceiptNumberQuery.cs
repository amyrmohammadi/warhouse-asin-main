using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Features.Inventory.DepartmentDocuments;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentReceipts.Queries.GetNextDepartmentReceiptNumber;

public sealed record GetNextDepartmentReceiptNumberQuery : IRequest<Result<string>>;

internal sealed class GetNextDepartmentReceiptNumberQueryHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetNextDepartmentReceiptNumberQuery, Result<string>>
{
    public async Task<Result<string>> Handle(GetNextDepartmentReceiptNumberQuery request, CancellationToken cancellationToken)
    {
        var repository = unitOfWork.Repository<DepartmentReceipt>();
        var numbers = await repository.ToListAsync(
            repository.Entities.Select(document => document.DocumentNumber), cancellationToken);
        return Result<string>.Success(NextDepartmentDocumentNumber.Compute(numbers));
    }
}
