namespace VypusknykPlus.Application.Entities;

/// <summary>A person in the Telegram bot, with the shop account and the admin they are connected to.</summary>
public class TelegramAccount
{
    /// <summary>Given by Telegram, not by the database.</summary>
    public long TelegramId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Username { get; set; }

    /// <summary>The buyer's account, or a guest made for the chat with the shop.</summary>
    public long? UserId { get; set; }
    public User? User { get; set; }
    /// <summary>Marks orders made in the bot without an account, like the token the site keeps on a device.</summary>
    public string GuestToken { get; set; } = string.Empty;

    /// <summary>No foreign key: the super admin (0) has no row in Admins.</summary>
    public long? AdminId { get; set; }
    /// <summary>AdminAccess.Stamp when it was connected: a changed password or role ends the connection, like a session.</summary>
    public string? AdminStamp { get; set; }

    /// <summary>The person stopped the bot, Telegram delivers nothing until they start it again.</summary>
    public bool IsBlocked { get; set; }
    public DateTime CreatedAt { get; set; }
}
