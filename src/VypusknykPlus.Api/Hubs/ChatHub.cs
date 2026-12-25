using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Hubs;

[Authorize]
public class ChatHub : Hub
{
    private const int MaxTextLength = 2000;

    private readonly IChatService _chatService;
    private readonly IAdminAccessService _access;

    public ChatHub(IChatService chatService, IAdminAccessService access)
    {
        _chatService = chatService;
        _access = access;
    }

    public override async Task OnConnectedAsync()
    {
        if (IsAdmin())
        {
            if (await CanUseChatsAsync())
                await Groups.AddToGroupAsync(Context.ConnectionId, "admins");
            await Groups.AddToGroupAsync(Context.ConnectionId, $"admin:{GetCallerId()}");
        }

        await base.OnConnectedAsync();
    }

    public async Task JoinConversation(long conversationId)
    {
        await EnsureParticipantAsync(conversationId);
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(conversationId));
    }

    public async Task SendMessage(long conversationId, string text)
    {
        await EnsureParticipantAsync(conversationId);
        text = text?.Trim() ?? "";
        if (text.Length is 0 or > MaxTextLength)
            throw new HubException($"Повідомлення має містити від 1 до {MaxTextLength} символів");

        var senderType = IsAdmin() ? ChatSenderType.Admin : ChatSenderType.User;
        var senderId = GetCallerId();

        var message = await _chatService.SaveMessageAsync(conversationId, senderType, senderId, text);
        var summary = await _chatService.GetConversationSummaryAsync(conversationId);

        await Clients.Group(GroupName(conversationId)).SendAsync("ReceiveMessage", message);
        await Clients.Group("admins").SendAsync("ConversationUpdated", summary);
    }

    public async Task MarkRead(long conversationId)
    {
        await EnsureParticipantAsync(conversationId);
        var readBy = IsAdmin() ? ChatSenderType.Admin : ChatSenderType.User;
        await _chatService.MarkMessagesReadAsync(conversationId, readBy);

        var summary = await _chatService.GetConversationSummaryAsync(conversationId);
        await Clients.Group("admins").SendAsync("ConversationUpdated", summary);
    }

    private async Task<bool> CanUseChatsAsync() =>
        (await _access.GetAsync(GetCallerId()))?.Can("chats") ?? false;

    // Admins need the "chats" page; a customer may only touch their own conversation
    private async Task EnsureParticipantAsync(long conversationId)
    {
        var allowed = IsAdmin()
            ? await CanUseChatsAsync()
            : await _chatService.IsOwnerAsync(conversationId, GetCallerId());

        if (!allowed) throw new HubException("Немає доступу до цієї розмови");
    }

    private static string GroupName(long conversationId) => $"conversation:{conversationId}";
    private bool IsAdmin() => Context.User?.IsInRole("Admin") ?? false;
    private long GetCallerId() => long.Parse(Context.User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0");
}
