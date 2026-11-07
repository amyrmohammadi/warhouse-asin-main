using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Warehouse.Application.Common.Authorization;
using Warehouse.Application.Common.Concurrency;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Validation;
using Warehouse.Application.Features.MasterData.Departments;
using Warehouse.Server.Contracts.MasterData;

namespace Warehouse.Server.Controllers;

[ApiController]
[Route("endpoint/master-data/departments")]
public sealed class DepartmentsController(ISender sender) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = PermissionPolicyNames.MasterData.Read)]
    public async Task<IActionResult> Get([FromQuery] GetDepartmentsQuery query, CancellationToken token) => Ok(await sender.Send(query, token));

    [HttpGet("validation-rules")]
    [Authorize(Policy = PermissionPolicyNames.MasterData.Read)]
    public IActionResult GetValidationRules() => Ok(Result<IReadOnlyDictionary<string, FieldValidationRules>>.Success(
        new Dictionary<string, FieldValidationRules> { ["title"] = new(true, 200), ["description"] = new(false, 1000) }));

    [HttpPost]
    [Authorize(Policy = PermissionPolicyNames.MasterData.Manage)]
    public async Task<IActionResult> Create([FromBody] TitledMasterDataRequest request, CancellationToken token) =>
        Respond(await sender.Send(new SaveDepartmentCommand(null, request.Title, request.Description), token));

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PermissionPolicyNames.MasterData.Manage)]
    public async Task<IActionResult> Update(Guid id, [FromBody] TitledMasterDataRequest request, CancellationToken token) =>
        Respond(await sender.Send(new SaveDepartmentCommand(id, request.Title, request.Description, request.ConcurrencyStamp), token));

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PermissionPolicyNames.MasterData.Manage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken token) => Respond(await sender.Send(new DeleteDepartmentCommand(id), token));

    private IActionResult Respond(Result result) => result.IsSuccess ? Ok(result)
        : result.Messages.Contains(ConcurrencyMessages.Conflict, StringComparer.Ordinal) ? Conflict(result) : BadRequest(result);
}
