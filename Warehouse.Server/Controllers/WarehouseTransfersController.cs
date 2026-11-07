using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Warehouse.Application.Common.Authorization;
using Warehouse.Application.Common.Models;
using Warehouse.Application.Features.Inventory.WarehouseStocks;

namespace Warehouse.Server.Controllers;

[ApiController]
[Route("endpoint/inventory/warehouse-transfers")]
[Authorize(Policy = PermissionPolicyNames.Inventory.WarehouseTransferManage)]
public sealed class WarehouseTransfersController(ISender sender) : ControllerBase
{
    [HttpGet("options")]
    public async Task<IActionResult> GetOptions(CancellationToken token) =>
        Ok(await sender.Send(new GetStockWarehouseOptionsQuery(), token));

    [HttpPost]
    public async Task<ActionResult<Result>> Create([FromBody] TransferWarehouseStockCommand request, CancellationToken token)
    {
        var result = await sender.Send(request, token);
        return result.IsSuccess ? Ok(result) : BadRequest(result);
    }
}
