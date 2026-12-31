using VypusknykPlus.Application.DTOs.Chat;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public interface IChatService
{
    Task<ChatConversation> GetOrCreateConversationAsync(long userId);
    Task<bool> IsOwnerAsync(long conversationId, long userId);
    Task<List<ChatConversationListItem>> GetConversationsAsync();
    Task<ChatConversationListItem> GetConversationSummaryAsync(long conversationId);
    /// <summary>One page of messages in a single answer.</summary>
    const int PageSize = 200;
    /// <summary>The latest messages, or those older than the given one. Oldest first.</summary>
    Task<List<ChatMessageDto>> GetMessagesAsync(long conversationId, long? before = null);
    Task<ChatMessageDto> SaveMessageAsync(long conversationId, ChatSenderType senderType, long senderId, string text, StoredChatFile? file = null);
    /// <summary>The file of a message in this very conversation.</summary>
    Task<StoredChatFile> GetFileAsync(long conversationId, long messageId);
    /// <summary>Bytes of all files in the conversation.</summary>
    Task<long> FilesSizeAsync(long conversationId);
    Task MarkMessagesReadAsync(long conversationId, ChatSenderType readBy);
}
