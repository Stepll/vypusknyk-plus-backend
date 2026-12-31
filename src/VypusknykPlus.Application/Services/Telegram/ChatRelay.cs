using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Chat;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services.Telegram;

/// <summary>Shows a new message to everybody who has the chat open on the site and in the panel.</summary>
public interface IChatPush
{
    Task MessageAsync(ChatMessageDto message, ChatConversationListItem conversation);
    Task ConversationAsync(ChatConversationListItem conversation);
}

public interface IChatRelay
{
    /// <summary>Saves a message and brings it to the other side, wherever it is: on the site, in the panel or in Telegram.</summary>
    /// <returns>Whether it was also sent to the buyer's Telegram.</returns>
    Task<bool> SendAsync(long conversationId, ChatSenderType sender, long senderId, string text, TelegramFile? file = null);
    /// <summary>A note about what the buyer did, only for the panel.</summary>
    Task NoteAsync(long conversationId, long userId, string text);
}

public class ChatRelay(AppDbContext db, IChatService chat, IChatPush push, ITelegramNotifier telegram) : IChatRelay
{
    public const int MaxTextLength = 2000;

    public async Task<bool> SendAsync(long conversationId, ChatSenderType sender, long senderId, string text, TelegramFile? file = null)
    {
        var conversation = await SaveAsync(conversationId, sender, senderId, text);
        if (sender == ChatSenderType.Admin)
            return await telegram.ToUserAsync(conversation.UserId, $"💬 <b>Менеджер Випускник+</b>\n{TelegramNotifier.E(text)}", new TelegramButton("Відповісти", "chat"));

        var from = await db.TelegramAccounts.Where(a => a.UserId == conversation.UserId && a.Username != null).Select(a => a.Username).FirstOrDefaultAsync();
        await telegram.ToAdminsAsync("chats", $"💬 <b>{TelegramNotifier.E(conversation.UserFullName)}</b>{(from is null ? "" : $" @{from}")}\n{TelegramNotifier.E(text)}",
            [new("Відповісти", $"ac:{conversationId}")], file);
        return false;
    }

    public async Task NoteAsync(long conversationId, long userId, string text) => await SaveAsync(conversationId, ChatSenderType.User, userId, text);

    private async Task<ChatConversationListItem> SaveAsync(long conversationId, ChatSenderType sender, long senderId, string text)
    {
        text = text.Trim();
        if (text.Length is 0 or > MaxTextLength) throw new ArgumentException($"Повідомлення має містити від 1 до {MaxTextLength} символів");
        var message = await chat.SaveMessageAsync(conversationId, sender, senderId, text);
        var conversation = await chat.GetConversationSummaryAsync(conversationId);
        await push.MessageAsync(message, conversation);
        return conversation;
    }
}
