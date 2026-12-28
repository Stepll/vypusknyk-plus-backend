using VypusknykPlus.Application.DTOs.Orders;

namespace VypusknykPlus.Application.Services;

public interface IOrderService
{
    Task<OrderResponse> CreateAsync(long? userId, CreateOrderRequest request, string source = OrderSource.Site);
    Task ConfirmDraftAsync(long orderId);
    Task<OrderDraftResponse> GetDraftAsync(string token);
    Task<OrderDraftResponse> UpdateDraftAsync(string token, UpdateOrderDraftRequest request);
    Task<OrderDraftResponse> ConfirmDraftAsync(string token, ConfirmOrderDraftRequest request, long? accountId);
    Task<OrderListResponse> GetUserOrdersAsync(long userId);
    Task<OrderResponse?> GetByIdAsync(long userId, long orderId);
    Task<OrderListResponse> GetGuestOrdersAsync(string guestToken);
    Task ClaimGuestOrdersAsync(long userId, string? guestToken);
}
