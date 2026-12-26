using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Controllers;

/// <summary>City and branch search for the checkout. The Nova Poshta key stays on the server.</summary>
[ApiController]
[Route("api/v1/nova-poshta")]
[EnableRateLimiting(RateLimits.Lookup)]
public class NovaPoshtaController(INovaPoshtaService novaPoshta) : ControllerBase
{
    [HttpGet("cities")]
    public async Task<ActionResult<List<NovaPoshtaCity>>> Cities([FromQuery] string? search, CancellationToken ct) =>
        Ok(await novaPoshta.SearchCitiesAsync(search ?? "", ct));

    [HttpGet("cities/{settlementRef:guid}/warehouses")]
    public async Task<ActionResult<List<NovaPoshtaWarehouse>>> Warehouses(Guid settlementRef, [FromQuery] string? search, CancellationToken ct) =>
        Ok(await novaPoshta.SearchWarehousesAsync(settlementRef, search, ct));

    [HttpGet("price")]
    public async Task<ActionResult<NovaPoshtaPrice>> Price(
        [FromQuery] Guid cityRef, [FromQuery] decimal amount, [FromQuery] bool cod, [FromQuery] decimal? afterpayment, [FromQuery] bool postomat, CancellationToken ct) =>
        Ok(await novaPoshta.GetPriceAsync(cityRef, amount, afterpayment ?? (cod ? amount : 0), postomat, ct));
}
