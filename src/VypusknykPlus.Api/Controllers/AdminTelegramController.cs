using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Api.Controllers;

/// <summary>Connects the Telegram of an admin to the panel. Everybody manages only their own.</summary>
[ApiController]
[Authorize(Roles = "Admin"), AnyAdmin]
[Route("api/v1/admin/auth/telegram")]
public class AdminTelegramController(TelegramAccounts accounts) : ControllerBase
{
    private long CurrentAdminId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<TelegramConnection>> Get() => Ok(await accounts.AdminConnectionAsync(CurrentAdminId));

    [HttpPost]
    public async Task<ActionResult<TelegramLinkResponse>> CreateLink([FromBody] ConnectAdminTelegramRequest request) =>
        Ok(await accounts.CreateAdminLinkAsync(CurrentAdminId, request.Password));

    [HttpDelete]
    public async Task<IActionResult> Disconnect()
    {
        await accounts.DisconnectAdminAsync(CurrentAdminId);
        return NoContent();
    }
}
