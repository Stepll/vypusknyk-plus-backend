namespace VypusknykPlus.Application.Entities;

/// <summary>An e-mail about an order that the buyer was sent. One of each kind per order.</summary>
public class CustomerEmail
{
    public const string Confirmation = "confirmation";
    public const string Production = "production";
    public const string Shipped = "shipped";
    public static string Tracking(string number) => $"tracking:{number}";
    public static string Payment(long paymentId) => $"payment:{paymentId}";

    public long Id { get; set; }
    public long OrderId { get; set; }
    public Order Order { get; set; } = null!;
    public string Kind { get; set; } = string.Empty;
    public DateTime SentAt { get; set; }
}
