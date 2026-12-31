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

/// <param name="InTelegram">Whether it was also sent to the buyer's Telegram.</param>
public record ChatSent(ChatMessageDto Message, bool InTelegram);

public interface IChatRelay
{
    /// <summary>Saves a message and brings it to the other side, wherever it is: on the site, in the panel or in Telegram.</summary>
    /// <param name="upload">A file with the message, the text may be empty then.</param>
    /// <param name="known">The same file or, without an upload, the only trace of it: the one Telegram already has.</param>
    Task<ChatSent> SendAsync(long conversationId, ChatSenderType sender, long senderId, string? text, ChatUpload? upload = null, TelegramFile? known = null);
    /// <summary>A note about what the buyer did, only for the panel.</summary>
    Task NoteAsync(long conversationId, long userId, string text, ChatUpload? upload = null);
}

public class ChatRelay(AppDbContext db, IChatService chat, IPrivateFiles files, IChatPush push, ITelegramNotifier telegram) : IChatRelay
{
    public const int MaxTextLength = 2000;

    public async Task<ChatSent> SendAsync(long conversationId, ChatSenderType sender, long senderId, string? text, ChatUpload? upload = null, TelegramFile? known = null)
    {
        var (message, conversation) = await SaveAsync(conversationId, sender, senderId, text, upload);
        var file = known ?? (message.File is { } saved ? new TelegramFile(null, saved.IsPicture ? "photo" : "document", message.Id) : null);
        var words = message.Text == "" ? "" : $"\n{TelegramNotifier.E(message.Text)}";
        if (sender == ChatSenderType.Admin)
            return new(message, await telegram.ToUserAsync(conversation.UserId, $"💬 <b>Менеджер Випускник+</b>{words}", [new("Відповісти", "chat")], file));

        var from = await db.TelegramAccounts.Where(a => a.UserId == conversation.UserId && a.Username != null).Select(a => a.Username).FirstOrDefaultAsync();
        await telegram.ToAdminsAsync("chats", $"💬 <b>{TelegramNotifier.E(conversation.UserFullName)}</b>{(from is null ? "" : $" @{from}")}{words}",
            [new("Відповісти", $"ac:{conversationId}")], file);
        return new(message, false);
    }

    public async Task NoteAsync(long conversationId, long userId, string text, ChatUpload? upload = null) =>
        await SaveAsync(conversationId, ChatSenderType.User, userId, text, upload);

    private async Task<(ChatMessageDto, ChatConversationListItem)> SaveAsync(long conversationId, ChatSenderType sender, long senderId, string? text, ChatUpload? upload)
    {
        text = text?.Trim() ?? "";
        if (text.Length > MaxTextLength || text.Length == 0 && upload is null)
            throw new ArgumentException($"Повідомлення має містити від 1 до {MaxTextLength} символів");

        var file = upload is null ? null : await StoreAsync(conversationId, upload);
        ChatMessageDto message;
        try { message = await chat.SaveMessageAsync(conversationId, sender, senderId, text, file); }
        catch when (file is not null)
        {
            await files.DeleteAsync(file.Key);
            throw;
        }
        var conversation = await chat.GetConversationSummaryAsync(conversationId);
        await push.MessageAsync(message, conversation);
        return (message, conversation);
    }

    private async Task<StoredChatFile> StoreAsync(long conversationId, ChatUpload upload)
    {
        ChatFile.CheckSize(upload.Size);
        var name = ChatFile.CleanName(upload.Name);
        if (await chat.FilesSizeAsync(conversationId) + upload.Size > ChatFile.MaxTotal)
            throw new ArgumentException("У цій розмові вже забагато файлів. Надішліть файл на пошту магазину");
        var type = await ImageFile.DetectAsync(upload.Content);
        var key = $"{Guid.NewGuid():N}{Path.GetExtension(name).ToLowerInvariant()}";
        await files.SaveAsync(key, upload.Content);
        return new(key, name, upload.Size, type);
    }
}
