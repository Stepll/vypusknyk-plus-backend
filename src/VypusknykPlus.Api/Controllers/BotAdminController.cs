using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.DTOs.Chat;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Assistant;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Api.Controllers;

/// <summary>
/// What an admin does from Telegram, with the rights of their role. Passwords, roles and settings are left out on purpose, as in the tools for AI assistants.
/// </summary>
[ApiController]
[Authorize(AuthenticationSchemes = BotAuth.BotAdmin, Roles = "Admin")]
[Route("api/v1/bot/admin")]
public class BotAdminController(AdminAssistant admin, ShopBot bot, TelegramAccounts accounts) : ControllerBase
{
    [HttpDelete("connection"), AnyAdmin]
    public async Task<IActionResult> Disconnect()
    {
        await accounts.DisconnectAdminAsync(long.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value));
        return NoContent();
    }

    [HttpGet("orders"), AdminPage("orders", ReadAlso = ["warehouse"])]
    public async Task<ActionResult<object>> Orders([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? status, [FromQuery] bool awaitingPayment,
        [FromQuery] string? search, [FromQuery] int limit = 10) => Ok(await admin.OrdersAsync(from, to, status, awaitingPayment, search, limit));

    [HttpGet("orders/statuses"), AdminPage("orders", ReadAlso = ["warehouse"])]
    public async Task<ActionResult<List<string>>> Statuses() => Ok(await bot.StatusesAsync());

    [HttpGet("orders/{number}"), AdminPage("orders", ReadAlso = ["warehouse"])]
    public async Task<ActionResult<object>> Order(string number) => Ok(await admin.OrderAsync(number));

    [HttpGet("orders/{number}/names"), AdminPage("orders", ReadAlso = ["warehouse"])]
    public async Task<ActionResult<object>> Names(string number) => Ok(await admin.NamesAsync([number]));

    [HttpPost("orders/{number}/status"), AdminPage("orders")]
    public async Task<ActionResult<object>> ChangeStatus(string number, [FromBody] BotStatusRequest request) =>
        Ok(await admin.ChangeStatusAsync(number, request.Status, request.Confirmed));

    [HttpPost("orders/{number}/payments"), AdminPage("orders")]
    public async Task<ActionResult<object>> RecordPayment(string number, [FromBody] BotPaymentRequest request) => Ok(await bot.RecordPaymentAsync(number, request));

    [HttpGet("chats"), AdminPage("chats")]
    public async Task<ActionResult<List<ChatConversationListItem>>> Chats() => Ok(await bot.ChatsAsync());

    [HttpGet("chats/{id:long}"), AdminPage("chats")]
    public async Task<ActionResult<object>> Chat(long id) => Ok(await bot.ChatAsync(id));

    [HttpPost("chats/{id:long}"), AdminPage("chats")]
    public async Task<ActionResult<object>> Answer(long id, [FromBody] BotChatRequest request) => Ok(await bot.AnswerAsync(id, request));

    [HttpPost("chats/{id:long}/file"), AdminPage("chats"), Consumes("multipart/form-data"), RequestSizeLimit(ChatFile.RequestSize)]
    public async Task<ActionResult<object>> AnswerWithFile(long id, [FromForm] ChatFileForm form) =>
        Ok(await bot.AnswerAsync(id, new(form.Text, form.FileId, form.Kind), form.Upload()));
}
