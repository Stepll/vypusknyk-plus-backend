using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Entities;

public class Order : BaseEntity
{
    public string OrderNumber { get; set; } = string.Empty;
    public long StatusId { get; set; }
    public OrderStatus OrderStatus { get; set; } = null!;
    /// <summary>One of OrderSource.</summary>
    public string Source { get; set; } = "site";
    /// <summary>What brought the buyer to the shop, one of VisitChannel. Null when unknown.</summary>
    public string? Channel { get; set; }
    /// <summary>The buyer's last click on a Google ad within 30 days before the order, see VisitChannel.AdClick. May be there with another Channel.</summary>
    public string? AdClick { get; set; }
    public decimal Total { get; set; }
    /// <summary>The shop pays for delivery. Fixed when the order is made, so a later change of the threshold does not break the promise.</summary>
    public bool FreeDelivery { get; set; }

    public DeliveryInfo Delivery { get; set; } = new();
    public RecipientInfo Recipient { get; set; } = new();

    public long DeliveryMethodId { get; set; }
    public DeliveryMethod DeliveryMethod { get; set; } = null!;
    public OrderWaybill? Waybill { get; set; }
    /// <summary>Parcel number typed in by hand (Ukrposhta). Nova Poshta parcels have a Waybill instead.</summary>
    public string? TrackingNumber { get; set; }

    public long PaymentMethodId { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = null!;

    public string? Email { get; set; }
    /// <summary>Where to write to the buyer: the address from the order, else from the account. Needs User loaded.</summary>
    public string? ContactEmail => !string.IsNullOrEmpty(Email) ? Email : string.IsNullOrEmpty(User?.Email) ? null : User.Email;
    public string? Comment { get; set; }

    public bool IsAnonymous { get; set; }
    public string? GuestToken { get; set; }
    /// <summary>Who asked to be told about an order made on the site without an account. An account has its own Telegram.</summary>
    public long? TelegramId { get; set; }

    public long? UserId { get; set; }
    public User? User { get; set; }

    public ICollection<OrderItem> Items { get; set; } = [];
    public ICollection<OrderPayment> Payments { get; set; } = [];
    public ICollection<CustomerEmail> CustomerEmails { get; set; } = [];

    public long? PromotionId { get; set; }
    public Promotion? Promotion { get; set; }
    public decimal PromotionDiscount { get; set; }

    public long? PromoCodeId { get; set; }
    public PromoCode? PromoCode { get; set; }
    public decimal PromoCodeDiscount { get; set; }
}
