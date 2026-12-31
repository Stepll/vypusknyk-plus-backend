using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.DTOs.Chat;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("chats")]
[Route("api/v1/admin/chats")]
public class AdminChatController(IChatService chat, IChatRelay relay) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<ChatConversationListItem>>> GetConversations() => Ok(await chat.GetConversationsAsync());

    [HttpGet("{conversationId:long}/messages")]
    public async Task<ActionResult<List<ChatMessageDto>>> GetMessages(long conversationId, [FromQuery] long? before) =>
        Ok(await chat.GetMessagesAsync(conversationId, before));

    [HttpPost("{conversationId:long}/files")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ChatFile.RequestSize)]
    public async Task<ActionResult<ChatMessageDto>> SendFile(long conversationId, [FromForm] ChatFileForm form)
    {
        await chat.GetConversationSummaryAsync(conversationId); // 404 before anything is stored
        var admin = long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        return Ok((await relay.SendAsync(conversationId, ChatSenderType.Admin, admin, form.Text, form.Upload())).Message);
    }

    [HttpGet("{conversationId:long}/files/{messageId:long}")]
    public async Task<IActionResult> GetFile(long conversationId, long messageId) => new ChatFileResult(await chat.GetFileAsync(conversationId, messageId));
}
