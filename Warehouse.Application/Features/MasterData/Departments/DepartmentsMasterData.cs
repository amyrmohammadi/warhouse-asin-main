using FluentValidation;
using MediatR;
using Warehouse.Application.Common.Concurrency;
using Warehouse.Application.Common.Interfaces.Repositories;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Filtering;
using Warehouse.Application.Common.Models.MasterData;
using Warehouse.Domain.Entities;

namespace Warehouse.Application.Features.MasterData.Departments;

public sealed record GetDepartmentsQuery : DataTableParameters, IRequest<Result<MasterDataListResult<TitledMasterDataSummary>>>
{
    public string? Title { get; init; }
    public string? Description { get; init; }
}
public sealed record SaveDepartmentCommand(Guid? Id, string Title, string? Description, Guid? ConcurrencyStamp = null)
    : IRequest<Result<TitledMasterDataSummary>>;
public sealed record DeleteDepartmentCommand(Guid Id) : IRequest<Result>;

internal sealed class GetDepartmentsValidator : AbstractValidator<GetDepartmentsQuery>
{
    public GetDepartmentsValidator()
    {
        RuleFor(query => query.PageNumber).InclusiveBetween(1, 1000000);
        RuleFor(query => query.PageSize).InclusiveBetween(1, 100);
        RuleFor(query => query.Search).MaximumLength(256);
        RuleFor(query => query.Title).MaximumLength(200);
        RuleFor(query => query.Description).MaximumLength(1000);
    }
}
internal sealed class SaveDepartmentValidator : AbstractValidator<SaveDepartmentCommand>
{
    public SaveDepartmentValidator()
    {
        RuleFor(command => command.Title).NotEmpty().MaximumLength(200);
        RuleFor(command => command.Description).MaximumLength(1000);
        RuleFor(command => command.Id).Must(id => id is null || id != Guid.Empty);
        RuleFor(command => command.ConcurrencyStamp).NotEmpty().When(command => command.Id.HasValue).WithMessage(ConcurrencyMessages.Conflict);
    }
}
internal sealed class DepartmentsHandler(IUnitOfWork<Guid> unitOfWork)
    : IRequestHandler<GetDepartmentsQuery, Result<MasterDataListResult<TitledMasterDataSummary>>>,
      IRequestHandler<SaveDepartmentCommand, Result<TitledMasterDataSummary>>, IRequestHandler<DeleteDepartmentCommand, Result>
{
    public async Task<Result<MasterDataListResult<TitledMasterDataSummary>>> Handle(GetDepartmentsQuery request, CancellationToken token)
    {
        var repository = unitOfWork.Repository<Department>();
        var query = repository.Entities;
        var total = await repository.CountAsync(query, token);
        if (!string.IsNullOrWhiteSpace(request.Search)) { var search = request.Search.Trim(); query = query.Where(value => value.Title.Contains(search) || (value.Description != null && value.Description.Contains(search))); }
        if (!string.IsNullOrWhiteSpace(request.Title)) query = query.Where(value => value.Title.Contains(request.Title.Trim()));
        if (!string.IsNullOrWhiteSpace(request.Description)) query = query.Where(value => value.Description != null && value.Description.Contains(request.Description.Trim()));
        var filtered = await repository.CountAsync(query, token);
        query = request.SortDescending ? query.OrderByDescending(value => value.Title).ThenBy(value => value.Id) : query.OrderBy(value => value.Title).ThenBy(value => value.Id);
        if (request.PaginationEnabled) query = query.Skip((request.PageNumber - 1) * request.PageSize).Take(request.PageSize);
        var rows = await repository.ToListAsync(query.Select(value => new TitledMasterDataSummary
        { Id = value.Id, ConcurrencyStamp = value.ConcurrencyStamp, Title = value.Title, Description = value.Description }), token);
        return Result<MasterDataListResult<TitledMasterDataSummary>>.Success(new(rows, total, filtered, request.PageNumber, request.PageSize, request.PaginationEnabled));
    }
    public async Task<Result<TitledMasterDataSummary>> Handle(SaveDepartmentCommand request, CancellationToken token)
    {
        await unitOfWork.BeginSerializableTransaction(token);
        var committed = false;
        try
        {
            var repository = unitOfWork.Repository<Department>();
            var department = request.Id.HasValue ? await repository.GetByIdAsync(request.Id.Value, token) : null;
            if (request.Id.HasValue && department is null) return Result<TitledMasterDataSummary>.Error("واحد پیدا نشد.");
            if (department is not null && department.ConcurrencyStamp != request.ConcurrencyStamp) return Result<TitledMasterDataSummary>.Error(ConcurrencyMessages.Conflict);
            if (await repository.CountAsync(repository.Entities.Where(value => value.Title == request.Title.Trim() && value.Id != request.Id), token) > 0)
                return Result<TitledMasterDataSummary>.Error("این عنوان واحد قبلاً ثبت شده است.");
            if (department is null) { department = new Department(request.Title, request.Description); await repository.AddAsync(department, token); }
            else { department.Update(request.Title, request.Description); department.TryAdvanceConcurrencyStamp(request.ConcurrencyStamp!.Value); }
            await unitOfWork.SaveAsync(token);
            await unitOfWork.CommitTransaction(token);
            committed = true;
            return Result<TitledMasterDataSummary>.Success(new() { Id = department.Id, ConcurrencyStamp = department.ConcurrencyStamp, Title = department.Title, Description = department.Description });
        }
        finally { if (!committed) await unitOfWork.RollBackTransaction(CancellationToken.None); }
    }
    public async Task<Result> Handle(DeleteDepartmentCommand request, CancellationToken token)
    {
        var repository = unitOfWork.Repository<Department>();
        var department = await repository.GetByIdAsync(request.Id, token);
        if (department is null) return Result.Error("واحد پیدا نشد.");
        var deliveries = unitOfWork.Repository<DepartmentDelivery>();
        var receipts = unitOfWork.Repository<DepartmentReceipt>();
        if (await deliveries.CountAsync(deliveries.Entities.Where(document => document.DepartmentId == request.Id), token) > 0 ||
            await receipts.CountAsync(receipts.Entities.Where(document => document.DepartmentId == request.Id), token) > 0)
            return Result.Error("این واحد در اسناد تحویل یا برگشت استفاده شده و قابل حذف نیست.");
        await repository.DeleteAsync(department, token);
        await unitOfWork.SaveAsync(token);
        return Result.Success();
    }
}
