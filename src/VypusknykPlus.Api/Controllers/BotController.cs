using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Assistant;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Api.Controllers;

/// <summary>For the Telegram bot only, see BotAuth. The catalogue and other public data the bot takes from the public API.</summary>
[ApiController]
[Authorize(AuthenticationSchemes = BotAuth.Bot)]
[Route("api/v1/bot")]
public class BotController(TelegramAccounts accounts, TelegramOutbox outbox, ShopBot bot, ShopAssistant assistant, IChatService chat) : ControllerBase
{
    private long Person => BotAuth.PersonOf(User);

    // ─── The bot itself, works during maintenance of the shop too ─────────────

    [HttpPost("service/hello")]
    public async Task<ActionResult<BotProfile>> Hello([FromBody] BotHelloRequest request) => Ok(await accounts.HelloAsync(Person, request));

    [HttpPost("service/link")]
    public async Task<ActionResult<BotLinkResponse>> Link([FromBody] BotLinkRequest request) => Ok(await accounts.LinkAsync(Person, request));

    [HttpGet("service/outbox")]
    public async Task<ActionResult<List<OutgoingMessage>>> Outbox([FromQuery] int limit = 30) => Ok(await outbox.NextAsync(limit));

    [HttpPost("service/outbox")]
    public async Task<IActionResult> Report([FromBody] List<DeliveryResult> results)
    {
        await outbox.ReportAsync(results);
        return NoContent();
    }

    /// <summary>The file of a queued message that Telegram has not seen yet.</summary>
    [HttpGet("service/files/{id:long}")]
    public async Task<IActionResult> QueuedFile(long id)
    {
        var (conversation, message) = await outbox.FileAsync(id);
        return new ChatFileResult(await chat.GetFileAsync(conversation, message));
    }

    // ─── Buyers ───────────────────────────────────────────────────────────────

    [HttpPost("account")]
    public async Task<ActionResult<BotProfile>> Register([FromBody] BotRegisterRequest request) => Ok(await accounts.RegisterAsync(Person, request));

    [HttpDelete("account")]
    public async Task<IActionResult> Disconnect()
    {
        await accounts.DisconnectBuyerAsync(Person);
        return NoContent();
    }

    public record NamesRequest(string? List);
    [HttpPost("names")]
    public async Task<ActionResult<object>> CheckNames([FromBody] NamesRequest request) => Ok(await assistant.CheckNamesAsync(request.List));

    [HttpGet("ribbon-options")]
    public async Task<ActionResult<object>> RibbonOptions() => Ok(await assistant.RibbonOptionsAsync());

    public record QuoteRequest(List<AssistantItem>? Items);
    [HttpPost("quote")]
    public async Task<ActionResult<object>> Quote([FromBody] QuoteRequest request) => Ok(await assistant.QuoteAsync(request.Items));

    [HttpGet("delivery-points")]
    public async Task<ActionResult<object>> DeliveryPoints([FromQuery] string? city, [FromQuery] Guid? settlement, [FromQuery] string? branch, CancellationToken ct) =>
        Ok(await assistant.FindDeliveryPointAsync(city, settlement, branch, ct));

    [HttpGet("orders")]
    public async Task<ActionResult<List<OrderResponse>>> Orders() => Ok(await bot.OrdersAsync(Person));

    [HttpGet("orders/{id:long}")]
    public async Task<ActionResult<BotOrder>> Order(long id) => Ok(await bot.OrderAsync(Person, id));

    [HttpPost("orders")]
    public async Task<ActionResult<BotOrder>> CreateOrder([FromBody] BotOrderRequest request) => Ok(await bot.CreateOrderAsync(Person, request));

    [HttpPost("orders/{id:long}/payment-proof")]
    public async Task<IActionResult> PaymentProof(long id, [FromBody] BotFileRequest file)
    {
        await bot.PaymentProofAsync(Person, id, file);
        return NoContent();
    }

    [HttpPost("orders/{id:long}/payment-proof/file")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ChatFile.RequestSize)]
    public async Task<IActionResult> PaymentProofFile(long id, [FromForm] ChatFileForm form)
    {
        await bot.PaymentProofAsync(Person, id, new(form.FileId, form.Kind), form.Upload());
        return NoContent();
    }

    [HttpPost("chat")]
    public async Task<IActionResult> Write([FromBody] BotChatRequest request)
    {
        await bot.WriteAsync(Person, request);
        return NoContent();
    }

    [HttpPost("chat/file")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ChatFile.RequestSize)]
    public async Task<IActionResult> WriteWithFile([FromForm] ChatFileForm form)
    {
        await bot.WriteAsync(Person, new(form.Text, form.FileId, form.Kind), form.Upload());
        return NoContent();
    }
}
