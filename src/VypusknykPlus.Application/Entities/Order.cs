using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Entities;

public class Order : BaseEntity
{
    public string OrderNumber { get; set; } = string.Empty;
    public long StatusId { get; set; }
    public OrderStatus OrderStatus { get; set; } = null!;
    public decimal Total { get; set; }
    /// <summary>The shop pays for delivery. Fixed when the order is made, so a later change of the threshold does not break the promise.</summary>
    public bool FreeDelivery { get; set; }

    public DeliveryInfo Delivery { get; set; } = new();
    public RecipientInfo Recipient { get; set; } = new();

    public long DeliveryMethodId { get; set; }
    public DeliveryMethod DeliveryMethod { get; set; } = null!;
    public OrderWaybill? Waybill { get; set; }

    public long PaymentMethodId { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = null!;

    public string? Email { get; set; }
    public string? Comment { get; set; }

    public bool IsAnonymous { get; set; }
    public string? GuestToken { get; set; }

    public long? UserId { get; set; }
    public User? User { get; set; }

    public ICollection<OrderItem> Items { get; set; } = [];
    public ICollection<OrderPayment> Payments { get; set; } = [];

    public long? PromotionId { get; set; }
    public Promotion? Promotion { get; set; }
    public decimal PromotionDiscount { get; set; }

    public long? PromoCodeId { get; set; }
    public PromoCode? PromoCode { get; set; }
    public decimal PromoCodeDiscount { get; set; }
}
