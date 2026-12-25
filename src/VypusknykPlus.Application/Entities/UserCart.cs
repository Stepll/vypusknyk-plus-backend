namespace VypusknykPlus.Application.Entities;

/// <summary>Snapshot of the storefront cart, so it follows the customer between devices.</summary>
public class UserCart
{
    public long UserId { get; set; }
    public User User { get; set; } = null!;
    public string ItemsJson { get; set; } = "[]";
    public DateTime UpdatedAt { get; set; }
}
