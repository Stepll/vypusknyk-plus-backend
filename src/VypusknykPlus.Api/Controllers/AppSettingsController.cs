using VypusknykPlus.Api.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.DTOs.AppSettings;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
public class AppSettingsController(IAppSettingsService appSettings, IOptions<TelegramSettings> telegram) : ControllerBase
{
    [HttpGet("api/v1/settings")]
    public async Task<ActionResult<Dictionary<string, string>>> GetPublic()
    {
        var result = await appSettings.GetPublicAsync();
        // The address may be somebody's home: only a buyer with such an order sees it
        result.Remove(Pickup.PlaceSetting);
        // Set on the server and not in the panel: the site shows the bot only while it works
        if (telegram.Value.IsEnabled) result["telegram_bot"] = telegram.Value.Name;
        return Ok(result);
    }

    [HttpGet("api/v1/admin/settings")]
    [Authorize(Roles = "Admin")]
    [AdminPage("settings.app")]
    public async Task<ActionResult<List<AppSettingResponse>>> GetAll()
    {
        var result = await appSettings.GetAllAsync();
        return Ok(result);
    }

    [HttpPut("api/v1/admin/settings")]
    [Authorize(Roles = "Admin")]
    [AdminPage("settings.app")]
    public async Task<IActionResult> UpdateMany([FromBody] List<UpdateAppSettingRequest> updates)
    {
        await appSettings.UpdateManyAsync(updates);
        return NoContent();
    }
}
