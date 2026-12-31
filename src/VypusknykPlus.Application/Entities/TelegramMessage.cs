namespace VypusknykPlus.Application.Entities;

/// <summary>
/// A message waiting for the bot to send it, so nothing is lost while the bot is down.
/// A sent one is deleted, or emptied when its key has to stop a repeat.
/// </summary>
public class TelegramMessage
{
    public long Id { get; set; }
    public long TelegramId { get; set; }
    /// <summary>Telegram HTML. Everything typed by people in it is already encoded.</summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>JSON: TelegramButton[]</summary>
    public string? Buttons { get; set; }
    /// <summary>A file the bot has received before, by its Telegram id. FileKind: photo or document.</summary>
    public string? FileId { get; set; }
    public string? FileKind { get; set; }
    /// <summary>Or a file from the chat, which the bot takes from the API.</summary>
    public long? ChatMessageId { get; set; }
    /// <summary>One message with this key per person.</summary>
    public string? Key { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime NextTryAt { get; set; }
    public int Attempts { get; set; }
    public DateTime? SentAt { get; set; }
}
