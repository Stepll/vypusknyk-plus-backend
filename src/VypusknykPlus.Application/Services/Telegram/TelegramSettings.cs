namespace VypusknykPlus.Application.Services.Telegram;

public class TelegramSettings
{
    /// <summary>The secret shared with the bot. Without it (or with a short one) the bot API is closed and nothing is queued.</summary>
    public string BotKey { get; set; } = string.Empty;
    /// <summary>Without @, for links t.me/{name}.</summary>
    public string BotUsername { get; set; } = string.Empty;

    public bool IsEnabled => BotKey.Trim().Length >= 32 && BotUsername.Trim().Length > 0;
    public string Name => BotUsername.Trim().TrimStart('@');
    public string Link(string start) => $"https://t.me/{Name}?start={start}";
}
