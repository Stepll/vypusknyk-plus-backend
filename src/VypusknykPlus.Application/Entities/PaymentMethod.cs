namespace VypusknykPlus.Application.Entities;

public class PaymentMethod : BaseEntity
{
    public const string CashOnDelivery = "cod";
    public const string Prepay50 = "prepay-50";
    public const string Prepay100 = "prepay-100";
    public const string Online = "online";

    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;

    public ICollection<Order> Orders { get; set; } = [];
}
