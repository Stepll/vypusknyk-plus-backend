namespace VypusknykPlus.Application.Entities;

public class RefreshToken
{
    public long Id { get; set; }
    /// <summary>SHA-256 of the token, see TokenHash.</summary>
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsRevoked { get; set; }

    /// <summary>One sign-in on one device: every refresh gives the next token of the same family.</summary>
    public string Family { get; set; } = string.Empty;

    /// <summary>When the token was exchanged for the next one.</summary>
    public DateTime? RotatedAt { get; set; }

    public long UserId { get; set; }
    public User User { get; set; } = null!;

    public bool IsExpired => DateTime.UtcNow >= ExpiresAt;
    public bool IsActive => !IsRevoked && !IsExpired;
}
