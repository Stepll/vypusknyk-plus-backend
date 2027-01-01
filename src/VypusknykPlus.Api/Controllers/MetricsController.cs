using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Controllers;

public record VisitRequest(string? Channel);
public record StepsRequest(string[]? Steps);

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

    /// <summary>The visit has come further, to an order at best.</summary>
    [HttpPost("steps")]
    [EnableRateLimiting(RateLimits.Lookup)]
    public IActionResult Steps(StepsRequest request)
    {
        foreach (var step in VisitStep.Known(request.Steps)) metrics.Count(Metric.Step(step));
        return NoContent();
    }
}
