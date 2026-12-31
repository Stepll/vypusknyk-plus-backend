using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using VypusknykPlus.Application.DTOs.Account;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/account")]
public class AccountController(ISavedDeliveryService delivery, TelegramAccounts telegram) : ControllerBase
{
    private long GetUserId() => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("delivery")]
    public async Task<ActionResult<SavedDeliveryResponse>> GetDelivery() =>
        await delivery.GetAsync(GetUserId()) is { } found ? Ok(found) : NoContent();

    [HttpPut("delivery")]
    public async Task<ActionResult<SavedDeliveryResponse>> SaveDelivery([FromBody] SaveDeliveryRequest request) =>
        Ok(await delivery.SaveAsync(GetUserId(), request));

    [HttpDelete("delivery")]
    public async Task<IActionResult> RemoveDelivery()
    {
        await delivery.RemoveAsync(GetUserId());
        return NoContent();
    }

    [HttpGet("telegram")]
    public async Task<ActionResult<TelegramConnection>> GetTelegram() => Ok(await telegram.BuyerConnectionAsync(GetUserId()));

    [HttpPost("telegram")]
    public ActionResult<TelegramLinkResponse> CreateTelegramLink() => Ok(telegram.CreateBuyerLink(GetUserId()));

    [HttpDelete("telegram")]
    public async Task<IActionResult> DisconnectTelegram()
    {
        await telegram.DisconnectUserAsync(GetUserId());
        return NoContent();
    }
}
