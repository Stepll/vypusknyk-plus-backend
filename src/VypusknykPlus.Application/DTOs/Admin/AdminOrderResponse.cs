using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.DTOs.Admin;

public class AdminOrderItemResponse
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>null for what a buyer made in the constructor</summary>
    public long? ProductId { get; set; }
    /// <summary>Only in the details of an order</summary>
    public string? Sku { get; set; }
    public int Quantity { get; set; }
    public decimal Price { get; set; }
    public NamesData? NamesData { get; set; }
    public RibbonCustomization? RibbonCustomization { get; set; }
    public BadgeCustomization? BadgeCustomization { get; set; }
    public CertificateCustomization? CertificateCustomization { get; set; }
    /// <summary>Whether a CorelDRAW file can be made: false for a ribbon whose product has no template, null for other goods. Only in the details of an order</summary>
    public bool? HasCorel { get; set; }
}

public class AdminOrderResponse
{
    public long Id { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string Status { get; set; } = string.Empty;
    /// <summary>site, agent, bot or admin.</summary>
    public string Source { get; set; } = string.Empty;
    /// <summary>What brought the buyer to the site, one of VisitChannel.</summary>
    public string? Channel { get; set; }
    /// <summary>The buyer clicked a Google ad within 30 days before the order.</summary>
    public bool FromAd { get; set; }
    /// <summary>Waits for a person's confirmation.</summary>
    public bool IsDraft { get; set; }
    public decimal Total { get; set; }
    public bool FreeDelivery { get; set; }
    public bool IsAnonymous { get; set; }
    public long? UserId { get; set; }
    public string? Email { get; set; }
    public string? Comment { get; set; }
    public string Payment { get; set; } = string.Empty;
    public string PaymentMethodName { get; set; } = string.Empty;
    public AdminRecipientResponse Recipient { get; set; } = new();
    public AdminDeliveryResponse Delivery { get; set; } = new();
    public WaybillResponse? Waybill { get; set; }
    /// <summary>Only in the details of an order</summary>
    public ParcelResponse? Parcel { get; set; }
    public string? TrackingNumber { get; set; }
    /// <summary>What must be paid before production; 0 for cash on delivery.</summary>
    public decimal RequiredPrepayment { get; set; }
    public decimal PaidAmount { get; set; }
    public List<OrderPaymentResponse> Payments { get; set; } = [];
    public List<CustomerEmailResponse> CustomerEmails { get; set; } = [];
    public List<AdminOrderItemResponse> Items { get; set; } = [];

    // Discounts
    public decimal PromotionDiscount { get; set; }
    public string? PromotionName { get; set; }
    public string? PromotionDiscountType { get; set; }
    public decimal? PromotionDiscountValue { get; set; }

    public decimal PromoCodeDiscount { get; set; }
    public string? PromoCodeDisplayName { get; set; }
    public string? PromoCodeDiscountType { get; set; }
    public decimal? PromoCodeDiscountValue { get; set; }
}

public class AdminRecipientResponse
{
    public string FullName { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
}

public class AdminDeliveryResponse
{
    public string Method { get; set; } = string.Empty;
    public string MethodName { get; set; } = string.Empty;
    public string? City { get; set; }
    public string? Warehouse { get; set; }
    public string? PostalCode { get; set; }
    public string? CityRef { get; set; }
    public string? WarehouseRef { get; set; }
}
