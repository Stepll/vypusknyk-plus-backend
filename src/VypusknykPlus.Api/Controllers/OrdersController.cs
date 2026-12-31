using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Microsoft.AspNetCore.RateLimiting;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/[controller]")]
public class OrdersController : ControllerBase
{
    private readonly IOrderService _orderService;
    private readonly IOrderPricingService _pricing;

    public OrdersController(IOrderService orderService, IOrderPricingService pricing)
    {
        _orderService = orderService;
        _pricing = pricing;
    }

    private long GetUserId() => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost]
    [RequestSizeLimit(BuyerData.PhotoBody)]
    [EnableRateLimiting(RateLimits.Order)]
    [AllowAnonymous]
    public async Task<ActionResult<OrderResponse>> Create([FromBody] CreateOrderRequest request)
    {
        long? userId = User.Identity?.IsAuthenticated == true ? GetUserId() : null;
        var response = await _orderService.CreateAsync(userId, request);
        return Created(string.Empty, response);
    }

    /// <summary>Current prices for cart items, in the same order.</summary>
    [HttpPost("quote")]
    [RequestSizeLimit(BuyerData.PhotoBody)]
    [EnableRateLimiting(RateLimits.Lookup)]
    [AllowAnonymous]
    public async Task<ActionResult<List<QuoteItemResponse>>> Quote([FromBody] QuoteRequest request)
    {
        if (request.Items.Count > BuyerData.MaxItems || request.Items.Any(i => i.Qty is < 1 or > 100_000 || BuyerData.TooLong(i) is not null))
            return BadRequest(new { message = "Некоректний вміст кошика" });

        var priced = await _pricing.PriceAsync(request.Items);
        return Ok(priced.Select(p => new QuoteItemResponse { BasePrice = p.BasePrice, LineTotal = p.LineTotal, Tiers = p.Tiers, Error = p.Error }));
    }

    [HttpGet]
    public async Task<ActionResult<OrderListResponse>> GetUserOrders()
    {
        var response = await _orderService.GetUserOrdersAsync(GetUserId());
        return Ok(response);
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<OrderResponse>> GetById(long id)
    {
        var response = await _orderService.GetByIdAsync(GetUserId(), id);
        if (response is null) return NotFound();
        return Ok(response);
    }

    [HttpGet("guest/{guestToken}")]
    [EnableRateLimiting(RateLimits.Lookup)]
    [AllowAnonymous]
    public async Task<ActionResult<OrderListResponse>> GetGuestOrders(string guestToken)
    {
        var response = await _orderService.GetGuestOrdersAsync(guestToken);
        return Ok(response);
    }

    /// <summary>A link that lets the buyer follow this order in Telegram. The token is the one the order was made with.</summary>
    [HttpPost("guest/{guestToken}/{id:long}/telegram")]
    [EnableRateLimiting(RateLimits.Lookup)]
    [AllowAnonymous]
    public async Task<ActionResult<TelegramInvite>> InviteToTelegram(string guestToken, long id, [FromServices] TelegramAccounts telegram) =>
        Ok(await telegram.InviteAsync(guestToken, id));

    /// <summary>What an AI assistant has collected, for the buyer to check. The token is a secret from the link.</summary>
    [HttpGet("draft/{token}")]
    [EnableRateLimiting(RateLimits.Lookup)]
    [AllowAnonymous]
    public async Task<ActionResult<OrderDraftResponse>> GetDraft(string token) => Ok(await _orderService.GetDraftAsync(token));

    [HttpPut("draft/{token}")]
    [RequestSizeLimit(BuyerData.PhotoBody)]
    [EnableRateLimiting(RateLimits.Order)]
    [AllowAnonymous]
    public async Task<ActionResult<OrderDraftResponse>> UpdateDraft(string token, [FromBody] UpdateOrderDraftRequest request) =>
        Ok(await _orderService.UpdateDraftAsync(token, request));

    [HttpPost("draft/{token}/confirm")]
    [EnableRateLimiting(RateLimits.Order)]
    [AllowAnonymous]
    public async Task<ActionResult<OrderDraftResponse>> ConfirmDraft(string token, [FromBody] ConfirmOrderDraftRequest request)
    {
        long? userId = User.Identity?.IsAuthenticated == true ? GetUserId() : null;
        return Ok(await _orderService.ConfirmDraftAsync(token, request, userId));
    }

    [HttpPost("claim")]
    public async Task<IActionResult> ClaimGuestOrders([FromBody] ClaimGuestOrdersRequest request)
    {
        await _orderService.ClaimGuestOrdersAsync(GetUserId(), request.GuestToken);
        return NoContent();
    }
}
