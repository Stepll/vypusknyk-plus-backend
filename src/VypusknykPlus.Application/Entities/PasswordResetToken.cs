namespace VypusknykPlus.Application.Entities;

public class PasswordResetToken
{
    public long Id { get; set; }
    /// <summary>SHA-256 of the token, see TokenHash.</summary>
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public bool IsUsed { get; set; }
    /// <summary>From the letter that completes a registration in the bot: the new password does not disconnect that Telegram.</summary>
    public bool KeepsTelegram { get; set; }

    public long UserId { get; set; }
    public User User { get; set; } = null!;

    public bool IsExpired => DateTime.UtcNow >= ExpiresAt;
    public bool IsValid => !IsUsed && !IsExpired;
}
