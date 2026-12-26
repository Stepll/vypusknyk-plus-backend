namespace VypusknykPlus.Application.Entities;

/// <summary>Money that came to the shop's account for an order, entered by an admin.</summary>
public class OrderPayment
{
    public long Id { get; set; }
    public long OrderId { get; set; }
    public Order Order { get; set; } = null!;

    public decimal Amount { get; set; }
    /// <summary>The day the money came.</summary>
    public DateOnly PaidOn { get; set; }
    public string? Note { get; set; }
    public string AdminName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// What must be on the account before production. AdminService.GetOrdersAsync has the same rule
    /// for the database, and the shop shows it in shopTerms.ts.
    /// </summary>
    public static decimal Required(string? paymentSlug, decimal total) => paymentSlug switch
    {
        PaymentMethod.Prepay50 => Math.Ceiling(total / 2),
        PaymentMethod.Prepay100 or PaymentMethod.Online => total,
        _ => 0,
    };
}
