using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using VypusknykPlus.Application.DTOs.Notifications;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Telegram;
using VypusknykPlus.Api.Infrastructure;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Route("api/v1/admin/notification-triggers")]
[Authorize(Roles = "Admin")]
[AdminPage("settings.notifications")]
public class AdminNotificationTriggersController : ControllerBase
{
    private readonly INotificationService _notifications;
    private readonly IAdminService _admin;
    private readonly TelegramAccounts _telegram;
    private readonly string? _superAdminEmail;

    public AdminNotificationTriggersController(INotificationService notifications, IAdminService admin, IConfiguration config, TelegramAccounts telegram)
    {
        _notifications = notifications;
        _admin = admin;
        _telegram = telegram;
        _superAdminEmail = config["Admin:Email"];
    }

    [HttpGet]
    public async Task<ActionResult<List<NotificationTriggerConfigResponse>>> GetAll()
        => Ok(await _notifications.GetTriggerConfigsAsync());

    [HttpGet("recipients")]
    public async Task<ActionResult<List<NotificationAdminRecipientDto>>> GetRecipients()
    {
        var dbAdmins = await _admin.GetAdminsAsync(1, 200);
        var result = new List<NotificationAdminRecipientDto>();

        if (!string.IsNullOrWhiteSpace(_superAdminEmail))
            result.Add(new NotificationAdminRecipientDto { Id = 0, FullName = "Super Admin", Email = _superAdminEmail });

        result.AddRange(dbAdmins.Items.Select(a => new NotificationAdminRecipientDto
        {
            Id = a.Id,
            FullName = a.FullName,
            Email = a.Email,
        }));

        var connected = await _telegram.AdminTelegramsAsync();
        foreach (var admin in result) admin.TelegramId = connected.TryGetValue(admin.Id, out var id) ? id.ToString() : null;

        return Ok(result);
    }

    [HttpPut("{triggerType}")]
    public async Task<IActionResult> Update(string triggerType, [FromBody] UpdateNotificationTriggerConfigRequest request)
    {
        await _notifications.UpdateTriggerConfigAsync(triggerType, request);
        return NoContent();
    }
}
