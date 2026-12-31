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
[Authorize]
[Route("api/v1/chat")]
public class ChatController(IChatService chat, IChatRelay relay, AttemptLimiter attempts) : ControllerBase
{
    private long UserId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("my")]
    public async Task<IActionResult> GetMyConversation() => Ok(new { (await chat.GetOrCreateConversationAsync(UserId)).Id });

    [HttpGet("my/messages")]
    public async Task<ActionResult<List<ChatMessageDto>>> GetMyMessages() =>
        Ok(await chat.GetMessagesAsync((await chat.GetOrCreateConversationAsync(UserId)).Id));

    [HttpPost("my/files")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ChatFile.RequestSize)]
    public async Task<ActionResult<ChatMessageDto>> SendFile([FromForm] ChatFileForm form)
    {
        if (!attempts.TryAdd("chat", UserId.ToString(), 20, TimeSpan.FromMinutes(1)))
            throw new TooManyRequestsException("Забагато повідомлень. Зачекайте хвилину");
        var conversation = await chat.GetOrCreateConversationAsync(UserId);
        return Ok((await relay.SendAsync(conversation.Id, ChatSenderType.User, UserId, form.Text, form.Upload())).Message);
    }

    [HttpGet("my/files/{messageId:long}")]
    public async Task<IActionResult> GetFile(long messageId) =>
        new ChatFileResult(await chat.GetFileAsync((await chat.GetOrCreateConversationAsync(UserId)).Id, messageId));
}
