using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Entities;

public class User : BaseEntity
{
    public bool IsGuest { get; set; }
    public string? Email { get; set; }
    public bool IsEmailVerified { get; set; }
    public string FullName { get; set; } = string.Empty;
    public bool IsNameVerified { get; set; }
    public string? Phone { get; set; }
    public bool IsPhoneVerified { get; set; }
    public string? PasswordHash { get; set; }
    public string? GoogleId { get; set; }
    /// <summary>Set by the buyer in the account. Null: the checkout takes the delivery of the last order.</summary>
    public SavedDelivery? SavedDelivery { get; set; }

    public ICollection<Order> Orders { get; set; } = [];
    public ICollection<SavedDesign> SavedDesigns { get; set; } = [];
    public ICollection<SavedBadgeDesign> SavedBadgeDesigns { get; set; } = [];
    public ICollection<CartItem> CartItems { get; set; } = [];
    public ICollection<RefreshToken> RefreshTokens { get; set; } = [];
}
