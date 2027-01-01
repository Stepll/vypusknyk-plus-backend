using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Ads;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("ads")]
[Route("api/v1/admin/ads")]
public class AdminAdsController(IAdsService ads, IAdminAccessService access) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<AdsOverview>> Get([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) => Ok(await ads.GetAsync(from, to, ct));

    [HttpGet("{campaignId:long}")]
    public async Task<ActionResult<AdCampaignDetail>> GetCampaign(long campaignId, CancellationToken ct) => Ok(await ads.GetCampaignAsync(campaignId, ct));

    [HttpPost]
    public async Task<IActionResult> Create(SaveAdCampaignRequest request) => Ok(new { id = await ads.CreateAsync(request) });

    [HttpPut("{campaignId:long}")]
    public async Task<IActionResult> Update(long campaignId, SaveAdCampaignRequest request)
    {
        await ads.UpdateAsync(campaignId, request);
        return NoContent();
    }

    [HttpPatch("{campaignId:long}/budget")]
    public async Task<IActionResult> SetBudget(long campaignId, AdCampaignBudgetRequest request)
    {
        await ads.SetBudgetAsync(campaignId, request.DailyBudget);
        return NoContent();
    }

    [HttpPatch("{campaignId:long}/state")]
    public async Task<IActionResult> SetState(long campaignId, AdCampaignStateRequest request)
    {
        await ads.SetStateAsync(campaignId, request.IsEnabled);
        return NoContent();
    }

    [HttpDelete("{campaignId:long}")]
    public async Task<IActionResult> Remove(long campaignId)
    {
        await ads.RemoveAsync(campaignId);
        return NoContent();
    }

    /// <summary>SuperAdmin only: the limit protects the owner's money from everyone else.</summary>
    [HttpPut("limit")]
    public async Task<IActionResult> SetLimit(AdsLimitRequest request)
    {
        var id = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        if ((await access.GetAsync(id))?.IsSuperAdmin != true) throw new ForbiddenException("Ліміт на рекламу змінює лише головний адмін");
        await ads.SetLimitAsync(request.MonthlyLimit);
        return NoContent();
    }
}
