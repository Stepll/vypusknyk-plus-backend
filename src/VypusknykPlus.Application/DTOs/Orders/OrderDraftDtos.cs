namespace VypusknykPlus.Application.DTOs.Orders;

/// <summary>An order collected by an AI assistant, as the page where the buyer checks it needs it.</summary>
public class OrderDraftResponse
{
    /// <summary>Changes with every edit. A confirmation or an edit of an older version is refused.</summary>
    public long Version { get; set; }
    public bool IsDraft { get; set; }
    /// <summary>Everything the buyer may correct; the page sends it back changed.</summary>
    public CreateOrderRequest Content { get; set; } = new();
    public OrderResponse Order { get; set; } = new();
    public decimal Discount { get; set; }
}

public class UpdateOrderDraftRequest
{
    public long Version { get; set; }
    public CreateOrderRequest Content { get; set; } = new();
}

public class ConfirmOrderDraftRequest
{
    public long Version { get; set; }
}
