using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("orders")]
[Route("api/v1/admin/orders/{id:long}/waybill")]
public class AdminWaybillsController(IWaybillService waybills) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<WaybillResponse>> Create(long id, [FromBody] CreateWaybillRequest request) =>
        Ok(await waybills.CreateAsync(id, request));

    [HttpDelete]
    public async Task<IActionResult> Delete(long id)
    {
        await waybills.DeleteAsync(id);
        return NoContent();
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<WaybillResponse>> Refresh(long id) => Ok(await waybills.RefreshAsync(id));

    [HttpGet("label")]
    public async Task<IActionResult> Label(long id) => File(await waybills.GetLabelAsync(id), "application/pdf");
}

[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("settings.delivery-methods")]
[Route("api/v1/admin/nova-poshta")]
public class AdminNovaPoshtaController(INovaPoshtaService novaPoshta) : ControllerBase
{
    /// <summary>Senders available for the stored key. Also a way to check that the key works.</summary>
    [HttpGet("senders")]
    public async Task<ActionResult<List<NovaPoshtaSenderInfo>>> Senders(CancellationToken ct) =>
        Ok(await novaPoshta.GetSendersAsync(ct));
}
