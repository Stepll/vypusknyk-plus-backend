using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Application.DTOs;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Api.Infrastructure;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("orders", ReadAlso = ["warehouse"])]
[Route("api/v1/admin/orders")]
public class AdminOrdersController : ControllerBase
{
    private readonly IAdminService _admin;
    private readonly IOrderPaymentService _payments;
    private readonly IOrderService _orders;
    private readonly ICorelService _corel;

    public AdminOrdersController(IAdminService admin, IOrderPaymentService payments, IOrderService orders, ICorelService corel)
    {
        _corel = corel;
        _admin = admin;
        _payments = payments;
        _orders = orders;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResponse<AdminOrderResponse>>> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null,
        [FromQuery] bool awaitingPayment = false,
        [FromQuery] string? source = null)
    {
        return Ok(await _admin.GetOrdersAsync(page, pageSize, status, awaitingPayment, source));
    }

    [HttpGet("board")]
    public async Task<ActionResult<List<OrderBoardColumn>>> GetBoard() => Ok(await _admin.GetOrderBoardAsync());

    [HttpGet("{id:long}")]
    public async Task<ActionResult<AdminOrderResponse>> GetById(long id)
    {
        var order = await _admin.GetOrderAsync(id);
        return order is null ? NotFound() : Ok(order);
    }

    /// <summary>A CorelDRAW file with a ribbon for every name</summary>
    [HttpGet("{id:long}/items/{itemId:long}/corel")]
    public async Task<CorelFileResult> GetCorel(long id, long itemId) => new(await _corel.ForOrderItemAsync(id, itemId));

    [HttpPatch("{id:long}/status")]
    public async Task<IActionResult> UpdateStatus(long id, [FromBody] UpdateOrderStatusRequest request)
    {
        var adminName = User.FindFirstValue(ClaimTypes.Name) ?? "";
        await _admin.UpdateOrderStatusAsync(id, request.Status, adminName);
        return NoContent();
    }

    /// <summary>Turns a draft made by an AI assistant into an ordinary order.</summary>
    [HttpPost("{id:long}/confirm")]
    public async Task<IActionResult> Confirm(long id)
    {
        await _orders.ConfirmDraftAsync(id);
        return NoContent();
    }

    [HttpPut("{id:long}/tracking")]
    public async Task<IActionResult> SetTrackingNumber(long id, [FromBody] SetTrackingNumberRequest request)
    {
        await _admin.SetTrackingNumberAsync(id, request.Number, User.FindFirstValue(ClaimTypes.Name) ?? "");
        return NoContent();
    }

    [HttpPost("{id:long}/payments")]
    public async Task<ActionResult<OrderPaymentResponse>> AddPayment(long id, [FromBody] AddOrderPaymentRequest request) =>
        Ok(await _payments.AddAsync(id, request, User.FindFirstValue(ClaimTypes.Name) ?? ""));

    [HttpDelete("{id:long}/payments/{paymentId:long}")]
    public async Task<IActionResult> DeletePayment(long id, long paymentId)
    {
        await _payments.DeleteAsync(id, paymentId);
        return NoContent();
    }
}
