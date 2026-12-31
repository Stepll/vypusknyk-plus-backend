using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Chat;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public class ChatService : IChatService
{
    private readonly AppDbContext _db;

    public ChatService(AppDbContext db) => _db = db;

    public async Task<ChatConversation> GetOrCreateConversationAsync(long userId)
    {
        var conversation = await _db.ChatConversations
            .FirstOrDefaultAsync(c => c.UserId == userId && !c.IsDeleted);

        if (conversation is not null)
            return conversation;

        conversation = new ChatConversation
        {
            UserId = userId,
            LastMessageAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        _db.ChatConversations.Add(conversation);
        await _db.SaveChangesAsync();
        return conversation;
    }

    public Task<bool> IsOwnerAsync(long conversationId, long userId) =>
        _db.ChatConversations.AnyAsync(c => c.Id == conversationId && c.UserId == userId);

    public async Task<List<ChatConversationListItem>> GetConversationsAsync()
    {
        return await Summaries(_db.ChatConversations).OrderByDescending(c => c.LastMessageAt).Take(500).ToListAsync();
    }

    public async Task<ChatConversationListItem> GetConversationSummaryAsync(long conversationId)
    {
        return await Summaries(_db.ChatConversations.Where(c => c.Id == conversationId)).FirstOrDefaultAsync()
            ?? throw new KeyNotFoundException($"Чат {conversationId} не знайдено");
    }

    public async Task<List<ChatMessageDto>> GetMessagesAsync(long conversationId, long? before = null)
    {
        var page = await _db.ChatMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId && !m.IsDeleted && (before == null || m.Id < before))
            .OrderByDescending(m => m.Id)
            .Take(IChatService.PageSize)
            .ToListAsync();
        page.Reverse();
        return page.Select(MapMessage).ToList();
    }

    public async Task<ChatMessageDto> SaveMessageAsync(long conversationId, ChatSenderType senderType, long senderId, string text, StoredChatFile? file = null)
    {
        var conversation = await _db.ChatConversations.FindAsync(conversationId)
            ?? throw new KeyNotFoundException($"Чат {conversationId} не знайдено");
        var now = DateTime.UtcNow;
        var message = new ChatMessage
        {
            ConversationId = conversationId,
            SenderType = senderType,
            SenderId = senderId,
            Text = text,
            FileKey = file?.Key,
            FileName = file?.Name,
            FileSize = file?.Size,
            FileType = file?.PictureType,
            SentAt = now,
            IsRead = false,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _db.ChatMessages.Add(message);
        conversation.LastMessageAt = now;
        conversation.UpdatedAt = now;

        await _db.SaveChangesAsync();
        return MapMessage(message);
    }

    public async Task<StoredChatFile> GetFileAsync(long conversationId, long messageId) =>
        await _db.ChatMessages.Where(m => m.Id == messageId && m.ConversationId == conversationId && m.FileKey != null)
            .Select(m => new StoredChatFile(m.FileKey!, m.FileName!, m.FileSize ?? 0, m.FileType)).FirstOrDefaultAsync()
        ?? throw new KeyNotFoundException("Файл не знайдено");

    public async Task<long> FilesSizeAsync(long conversationId) =>
        await _db.ChatMessages.Where(m => m.ConversationId == conversationId).SumAsync(m => m.FileSize) ?? 0;

    public async Task MarkMessagesReadAsync(long conversationId, ChatSenderType readBy)
    {
        // readBy = Admin → mark User messages as read (admin reads user's messages)
        // readBy = User  → mark Admin messages as read (user reads admin's messages)
        var senderType = readBy == ChatSenderType.Admin ? ChatSenderType.User : ChatSenderType.Admin;

        var unread = await _db.ChatMessages
            .Where(m => m.ConversationId == conversationId && m.SenderType == senderType && !m.IsRead && !m.IsDeleted)
            .ToListAsync();

        foreach (var m in unread)
        {
            m.IsRead = true;
            m.UpdatedAt = DateTime.UtcNow;
        }

        await _db.SaveChangesAsync();
    }

    // Counted by the database: loading every message of every buyer gets slower each day
    private static IQueryable<ChatConversationListItem> Summaries(IQueryable<ChatConversation> conversations) =>
        conversations.AsNoTracking().Select(c => new ChatConversationListItem
        {
            Id = c.Id,
            UserId = c.UserId,
            UserFullName = c.User.FullName,
            UserEmail = c.User.Email,
            LastMessage = c.Messages.Where(m => !m.IsDeleted).OrderByDescending(m => m.Id)
                .Select(m => m.Text == "" ? "📎 " + m.FileName : m.Text).FirstOrDefault(),
            LastMessageAt = c.Messages.Where(m => !m.IsDeleted).OrderByDescending(m => m.Id).Select(m => (DateTime?)m.SentAt).FirstOrDefault(),
            UnreadCount = c.Messages.Count(m => m.SenderType == ChatSenderType.User && !m.IsRead && !m.IsDeleted),
            IsClosedByAdmin = c.IsClosedByAdmin,
        });

    private static ChatMessageDto MapMessage(ChatMessage m) => new()
    {
        Id = m.Id,
        ConversationId = m.ConversationId,
        SenderType = m.SenderType.ToString(),
        SenderId = m.SenderId,
        Text = m.Text,
        File = m.FileKey is null ? null : new(m.FileName!, m.FileSize ?? 0, m.FileType is not null),
        SentAt = m.SentAt,
        IsRead = m.IsRead,
    };
}
