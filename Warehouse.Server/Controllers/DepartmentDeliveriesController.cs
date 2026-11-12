using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Warehouse.Application.Common.Authorization;
using Warehouse.Application.Common.Concurrency;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Common.Models.Inventory;
using Warehouse.Application.Features.Inventory.DepartmentDocuments;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Commands.SaveDepartmentDelivery;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Commands.DeleteDepartmentDelivery;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Queries.GetDepartmentDeliveryById;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Queries.GetDepartmentDeliveries;
using Warehouse.Application.Features.Inventory.DepartmentDeliveries.Queries.GetNextDepartmentDeliveryNumber;
using Warehouse.Server.Contracts.Inventory;

namespace Warehouse.Server.Controllers;

[ApiController]
[Route("endpoint/inventory/department-deliveries")]
public sealed class DepartmentDeliveriesController(ISender sender) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = PermissionPolicyNames.Inventory.DepartmentDeliveriesRead)]
    public async Task<IActionResult> Get([FromQuery] GetDepartmentDeliveriesQuery query, CancellationToken token) =>
        Ok(await sender.Send(query, token));

    [HttpGet("items")]
    [Authorize(Policy = PermissionPolicyNames.Inventory.DepartmentDeliveriesRead)]
    public async Task<IActionResult> GetItems([FromQuery] GetDepartmentDeliveryItemsQuery query, CancellationToken token) =>
        Ok(await sender.Send(query, token));

    [HttpGet("metrics")]
    [Authorize(Policy = PermissionPolicyNames.Inventory.DepartmentDeliveriesRead)]
    public async Task<IActionResult> GetMetrics(CancellationToken token) =>
        Ok(await sender.Send(new GetDepartmentDeliveryMetricsQuery(), token));

    [HttpGet("options")]
    [Authorize(Policy = PermissionPolicyNames.Inventory.DepartmentDeliveriesRead)]
    public async Task<IActionResult> GetOptions(CancellationToken token) =>
        Ok(await sender.Send(new GetDepartmentDocumentOptionsQuery(), token));

    [HttpGet("next-number")]
    [Authorize(Policy = PermissionPolicyNames.Inventory.DepartmentDeliveriesCreate)]
    public async Task<IActionResult> GetNextNumber(CancellationToken token) =>
        Ok(await sender.Send(new GetNextDepartmentDeliveryNumberQuery(), token));

    [HttpGet("{id:guid}")]
    [Authorize(Policy = PermissionPolicyNames.Inventory.DepartmentDeliveriesRead)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken token)
    {
        var result = await sender.Send(new GetDepartmentDeliveryByIdQuery(id), token);
        return result.IsSuccess ? Ok(result) : NotFound(result);
    }

    [HttpPost]
    [Authorize(Policy = PermissionPolicyNames.Inventory.DepartmentDeliveriesCreate)]
    public async Task<IActionResult> Create([FromBody] SaveDepartmentDocumentRequest request, CancellationToken token)
    {
        var result = await sender.Send(ToCommand(null, request), token);
        return result.IsSuccess ? CreatedAtAction(nameof(GetById), new { id = result.Data!.Id }, result) : BadRequest(result);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = PermissionPolicyNames.Inventory.DepartmentDeliveriesUpdate)]
    public async Task<IActionResult> Update(Guid id, [FromBody] SaveDepartmentDocumentRequest request, CancellationToken token)
    {
        var result = await sender.Send(ToCommand(id, request), token);
        return WriteResult(result);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = PermissionPolicyNames.Inventory.DepartmentDeliveriesDelete)]
    public async Task<IActionResult> Delete(Guid id, [FromQuery] Guid concurrencyStamp, CancellationToken token) =>
        WriteResult(await sender.Send(new DeleteDepartmentDeliveryCommand(id, concurrencyStamp), token));

    private IActionResult WriteResult(Result result) => result.IsSuccess ? Ok(result)
        : result.Messages.Contains(ConcurrencyMessages.Conflict, StringComparer.Ordinal) ? Conflict(result) : BadRequest(result);

    private static SaveDepartmentDeliveryCommand ToCommand(Guid? id, SaveDepartmentDocumentRequest request) =>
        new(id, request.DocumentNumber, request.Date, request.WarehouseId, request.DepartmentId,
            request.PersonId, request.Items, request.Description, request.ConcurrencyStamp);
}
