using MediatR;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Application.Common.Models.MasterData;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.Inventory.DepartmentDocuments;

public sealed record GetDepartmentDocumentOptionsQuery : IRequest<Result<DepartmentDocumentOptions>>;

internal sealed class GetDepartmentDocumentOptionsHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetDepartmentDocumentOptionsQuery, Result<DepartmentDocumentOptions>>
{
    public async Task<Result<DepartmentDocumentOptions>> Handle(GetDepartmentDocumentOptionsQuery request, CancellationToken token)
    {
        var warehouses = unitOfWork.Repository<StorageWarehouse>();
        var departments = unitOfWork.Repository<Department>();
        var people = unitOfWork.Repository<Person>();
        return Result<DepartmentDocumentOptions>.Success(new DepartmentDocumentOptions
        {
            Warehouses = await warehouses.ToListAsync(warehouses.Entities.OrderBy(warehouse => warehouse.Title).ThenBy(warehouse => warehouse.Id)
                .Select(warehouse => new TitledMasterDataSummary { Id = warehouse.Id, ConcurrencyStamp = warehouse.ConcurrencyStamp,
                    Title = warehouse.Title, Description = warehouse.Description }), token),
            Departments = await departments.ToListAsync(departments.Entities.OrderBy(department => department.Title).ThenBy(department => department.Id)
                .Select(department => new TitledMasterDataSummary { Id = department.Id, ConcurrencyStamp = department.ConcurrencyStamp,
                    Title = department.Title, Description = department.Description }), token),
            People = await people.ToListAsync(people.Entities.OrderBy(person => person.FullName).ThenBy(person => person.Id)
                .Select(person => new PersonSummary { Id = person.Id, ConcurrencyStamp = person.ConcurrencyStamp,
                    FullName = person.FullName, PhoneNumber = person.PhoneNumber }), token)
        });
    }
}
