using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Application.DTOs.Orders;

public class QuoteRequest
{
    public List<CreateOrderItemRequest> Items { get; set; } = [];
}

public class QuoteItemResponse
{
    public decimal BasePrice { get; set; }
    public decimal LineTotal { get; set; }
    /// <summary>Prices by quantity, only for ribbons.</summary>
    public List<PriceTier>? Tiers { get; set; }
    public string? Error { get; set; }
}
