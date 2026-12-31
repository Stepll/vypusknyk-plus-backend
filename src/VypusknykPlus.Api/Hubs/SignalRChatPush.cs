using Microsoft.AspNetCore.SignalR;
using VypusknykPlus.Application.DTOs.Chat;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Api.Hubs;

public class SignalRChatPush(IHubContext<ChatHub> hub) : IChatPush
{
    public async Task MessageAsync(ChatMessageDto message, ChatConversationListItem conversation)
    {
        await hub.Clients.Group(ChatHub.GroupName(message.ConversationId)).SendAsync("ReceiveMessage", message);
        await ConversationAsync(conversation);
    }

    public Task ConversationAsync(ChatConversationListItem conversation) => hub.Clients.Group("admins").SendAsync("ConversationUpdated", conversation);
}
