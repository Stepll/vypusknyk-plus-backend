namespace VypusknykPlus.Application.DTOs.Orders;

public class QuoteRequest
{
    public List<CreateOrderItemRequest> Items { get; set; } = [];
}

public class QuoteItemResponse
{
    public decimal BasePrice { get; set; }
    public decimal LineTotal { get; set; }
    public string? Error { get; set; }
}
