using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Api.Infrastructure;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("dashboard")]
[Route("api/v1/admin/dashboard")]
public class AdminDashboardController : ControllerBase
{
    private readonly IDashboardService _dashboard;
    private readonly IMetricsService _metrics;

    public AdminDashboardController(IDashboardService dashboard, IMetricsService metrics) => (_dashboard, _metrics) = (dashboard, metrics);

    /// <summary>Both days are Kyiv days and are included.</summary>
    [HttpGet("metrics")]
    public async Task<ActionResult<MetricsResponse>> GetMetrics([FromQuery] DateOnly from, [FromQuery] DateOnly to) => Ok(await _metrics.GetAsync(from, to));

    /// <summary>Apart from the metrics: it waits for Google and may fail.</summary>
    [HttpGet("search")]
    public async Task<ActionResult<GoogleSearchResponse>> GetSearch([FromServices] IGoogleSearch search, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        Ok(await search.GetAsync(from, to, ct));

    [HttpGet]
    public async Task<ActionResult<DashboardResponse>> Get()
    {
        return Ok(await _dashboard.GetAsync());
    }

    [HttpGet("stats")]
    public async Task<ActionResult<DashboardStatsResponse>> GetStats([FromQuery] string period = "month")
    {
        return Ok(await _dashboard.GetStatsAsync(period));
    }

    [HttpGet("chart")]
    public async Task<ActionResult<DashboardChartResponse>> GetChart([FromQuery] string period = "month")
    {
        return Ok(await _dashboard.GetChartAsync(period));
    }

    [HttpGet("distributions")]
    public async Task<ActionResult<DashboardDistributionsResponse>> GetDistributions([FromQuery] string period = "month")
    {
        return Ok(await _dashboard.GetDistributionsAsync(period));
    }

    [HttpGet("top-items")]
    public async Task<ActionResult<DashboardTopItemsResponse>> GetTopItems(
        [FromQuery] string period = "month",
        [FromQuery] string metric = "orders")
    {
        return Ok(await _dashboard.GetTopItemsAsync(period, metric));
    }

    [HttpGet("low-stock")]
    public async Task<ActionResult<DashboardLowStockResponse>> GetLowStock()
    {
        return Ok(await _dashboard.GetLowStockAsync());
    }

    [HttpGet("designs")]
    public async Task<ActionResult<DashboardDesignsBlock>> GetDesigns([FromQuery] string period = "week")
    {
        return Ok(await _dashboard.GetDesignsAsync(period));
    }

    [HttpGet("sales-by-category")]
    public async Task<ActionResult<SalesByCategoryResponse>> GetSalesByCategory([FromQuery] string period = "month")
    {
        return Ok(await _dashboard.GetSalesByCategoryAsync(period));
    }
}
