namespace VypusknykPlus.Application.Entities;

public enum ChatSenderType { User, Admin }

public class ChatMessage : BaseEntity
{
    public long ConversationId { get; set; }
    public ChatConversation Conversation { get; set; } = null!;
    public ChatSenderType SenderType { get; set; }
    public long SenderId { get; set; }
    public string Text { get; set; } = string.Empty;
    /// <summary>The key in the private storage, null for a message without a file. The text may be empty then.</summary>
    public string? FileKey { get; set; }
    public string? FileName { get; set; }
    public long? FileSize { get; set; }
    /// <summary>Only for pictures the browser may show: "image/png". Everything else is given out as a download.</summary>
    public string? FileType { get; set; }
    public DateTime SentAt { get; set; }
    public bool IsRead { get; set; }
}
