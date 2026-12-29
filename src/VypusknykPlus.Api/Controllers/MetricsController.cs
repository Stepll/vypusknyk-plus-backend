using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Controllers;

public record VisitRequest(string? Channel);

[ApiController]
[Route("api/v1/metrics")]
public class MetricsController(IMetricsService metrics) : ControllerBase
{
    /// <summary>The shop reports the start of a visit. Neither the address nor the page is kept.</summary>
    [HttpPost("visit")]
    [EnableRateLimiting(RateLimits.Lookup)]
    public IActionResult Visit(VisitRequest request)
    {
        if (VisitChannel.Known(request.Channel) is { } channel) metrics.Count(Metric.Visit(channel));
        return NoContent();
    }
}
