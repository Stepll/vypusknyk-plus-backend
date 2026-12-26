namespace VypusknykPlus.Application.Entities;

/// <summary>Nova Poshta waybill (ТТН) of an order.</summary>
public class OrderWaybill
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public Order Order { get; set; } = null!;

    public string DocumentRef { get; set; } = string.Empty;
    public string Number { get; set; } = string.Empty;
    public decimal DeliveryCost { get; set; }
    /// <summary>The shop pays Nova Poshta for delivery instead of the buyer.</summary>
    public bool SenderPays { get; set; }
    /// <summary>Money collected from the buyer on delivery; 0 when the order is already paid.</summary>
    public decimal Afterpayment { get; set; }
    public string? EstimatedDelivery { get; set; }

    public int StatusCode { get; set; } = 1;
    public string Status { get; set; } = string.Empty;
    public DateTime? StatusUpdatedAt { get; set; }
    /// <summary>When the buyer was e-mailed the number; null if not yet or if sending failed.</summary>
    public DateTime? CustomerNotifiedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
