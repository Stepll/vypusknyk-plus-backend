using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Notifications;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Application.Services;

public class NotificationService : INotificationService
{
    private static readonly Dictionary<string, string> TriggerDisplayNames = new()
    {
        ["new_order"] = "Нове замовлення",
        ["order_status_changed"] = "Замовлення змінило статус",
        ["parcel_refused"] = "Покупець не забрав посилку",
        ["new_user"] = "Нова реєстрація користувача"
    };

    private static readonly string[] AllTriggerTypes = ["new_order", "order_status_changed", "parcel_refused", "new_user"];

    private readonly AppDbContext _db;
    private readonly INotificationPushService _push;
    private readonly IEmailService _email;
    private readonly ITelegramNotifier _telegram;
    private readonly string _adminPanelUrl;

    public NotificationService(AppDbContext db, INotificationPushService push, IEmailService email, IOptions<EmailSettings> settings, ITelegramNotifier telegram)
    {
        _db = db;
        _push = push;
        _email = email;
        _telegram = telegram;
        _adminPanelUrl = settings.Value.AdminPanelUrl.TrimEnd('/');
    }

    public async Task OnNewOrderAsync(long orderId, string orderNumber, Dictionary<string, string> context)
    {
        context["orderUrl"] = $"{_adminPanelUrl}/orders/{orderId}";
        var config = await _db.NotificationTriggerConfigs.FindAsync("new_order");
        if (config is null) return;

        var title = ApplyTemplate(config.SystemTitle, context)
            .OrDefault($"Нове замовлення #{context.GetValueOrDefault("orderNumber")}");
        var body = ApplyTemplate(config.SystemMessage, context)
            .OrDefault($"від {context.GetValueOrDefault("customerName")}");

        if (config.SystemEnabled)
        {
            var adminIds = JsonSerializer.Deserialize<List<long>>(config.SystemAdminIds) ?? [];
            if (adminIds.Count > 0)
                await DispatchAsync(adminIds, new AdminNotification
                {
                    TriggerType = "new_order",
                    Title = title,
                    Body = body,
                    EntityType = "order",
                    EntityId = orderId,
                    IsRead = false,
                    CreatedAt = DateTime.UtcNow
                });
        }

        await SendTelegramAsync(config, context, title, NewOrderText(context));
        if (config.EmailEnabled)
            await SendEmailsAsync(config, context, title);
    }

    private static string NewOrderText(Dictionary<string, string> context)
    {
        string Get(string key) => context.GetValueOrDefault(key, "");
        return string.Join("\n", new[]
        {
            $"{Get("customerName")}, {Get("customerPhone")}", $"Сума: {Get("total")} грн, позицій: {Get("itemCount")}",
            string.Join(", ", new[] { Get("deliveryMethod"), Get("deliveryCity") }.Where(s => s != "")), Get("paymentMethod"),
            Get("comment") is { Length: > 0 } comment ? $"Коментар: {comment}" : "",
        }.Where(line => line != ""));
    }

    public async Task OnOrderStatusChangedAsync(long orderId, string orderNumber, string newStatusName, Dictionary<string, string> context)
    {
        context["orderUrl"] = $"{_adminPanelUrl}/orders/{orderId}";
        await DispatchStatusTriggerAsync("order_status_changed", orderId, context);
        await DispatchStatusTriggerAsync($"order_status_changed:{newStatusName}", orderId, context);
    }

    public async Task OnParcelRefusedAsync(long orderId, Dictionary<string, string> context)
    {
        context["orderUrl"] = $"{_adminPanelUrl}/orders/{orderId}";
        var number = context.GetValueOrDefault("orderNumber", "");
        await DispatchOrderTriggerAsync("parcel_refused", orderId, context,
            $"Посилку не забрали: замовлення #{number}",
            $"{context.GetValueOrDefault("customerName")}, {context.GetValueOrDefault("customerPhone")}. ТТН {context.GetValueOrDefault("waybillNumber")}: {context.GetValueOrDefault("parcelStatus")}");
    }

    private Task DispatchStatusTriggerAsync(string triggerType, long orderId, Dictionary<string, string> context) =>
        DispatchOrderTriggerAsync(triggerType, orderId, context, "Статус замовлення змінено",
            $"Замовлення #{context.GetValueOrDefault("orderNumber", "")} → {context.GetValueOrDefault("statusName", "")}");

    private async Task DispatchOrderTriggerAsync(
        string triggerType, long orderId, Dictionary<string, string> context, string defaultTitle, string defaultBody)
    {
        var config = await _db.NotificationTriggerConfigs.FindAsync(triggerType);
        if (config is null) return;

        var title = ApplyTemplate(config.SystemTitle, context)
            .OrDefault(defaultTitle);
        var body = ApplyTemplate(config.SystemMessage, context)
            .OrDefault(defaultBody);

        if (config.SystemEnabled)
        {
            var adminIds = JsonSerializer.Deserialize<List<long>>(config.SystemAdminIds) ?? [];
            if (adminIds.Count > 0)
                await DispatchAsync(adminIds, new AdminNotification
                {
                    TriggerType = triggerType,
                    Title = title,
                    Body = body,
                    EntityType = "order",
                    EntityId = orderId,
                    IsRead = false,
                    CreatedAt = DateTime.UtcNow
                });
        }

        await SendTelegramAsync(config, context, defaultTitle, defaultBody);
        if (config.EmailEnabled)
            await SendEmailsAsync(config, context, title, defaultBody);
    }

    public async Task OnNewUserAsync(long userId, Dictionary<string, string> context)
    {
        context["userUrl"] = $"{_adminPanelUrl}/users/{userId}";
        var config = await _db.NotificationTriggerConfigs.FindAsync("new_user");
        if (config is null) return;

        var fullName = context.GetValueOrDefault("fullName", "");
        var email = context.GetValueOrDefault("email", "");

        var title = ApplyTemplate(config.SystemTitle, context)
            .OrDefault("Нова реєстрація");
        var body = ApplyTemplate(config.SystemMessage, context)
            .OrDefault(string.IsNullOrEmpty(email) ? fullName : $"{fullName} ({email})");

        if (config.SystemEnabled)
        {
            var adminIds = JsonSerializer.Deserialize<List<long>>(config.SystemAdminIds) ?? [];
            if (adminIds.Count > 0)
                await DispatchAsync(adminIds, new AdminNotification
                {
                    TriggerType = "new_user",
                    Title = title,
                    Body = body,
                    EntityType = "user",
                    EntityId = userId,
                    IsRead = false,
                    CreatedAt = DateTime.UtcNow
                });
        }

        await SendTelegramAsync(config, context, "Нова реєстрація", string.Join("\n", new[] { fullName, email, context.GetValueOrDefault("phone", "") }.Where(s => s != "")));

        if (config.EmailEnabled)
            await SendEmailsAsync(config, context, title);
    }

    public async Task<List<AdminNotificationDto>> GetMyNotificationsAsync(long adminId, int limit = 50)
    {
        return await _db.AdminNotifications
            .Where(n => n.AdminId == adminId)
            .OrderByDescending(n => n.CreatedAt)
            .Take(limit)
            .Select(n => ToDto(n))
            .ToListAsync();
    }

    public async Task MarkReadAsync(long notificationId, long adminId)
    {
        var n = await _db.AdminNotifications
            .FirstOrDefaultAsync(n => n.Id == notificationId && n.AdminId == adminId);
        if (n is null) return;
        n.IsRead = true;
        await _db.SaveChangesAsync();
    }

    public async Task MarkAllReadAsync(long adminId)
    {
        await _db.AdminNotifications
            .Where(n => n.AdminId == adminId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
    }

    public async Task<int> GetUnreadCountAsync(long adminId)
    {
        return await _db.AdminNotifications
            .CountAsync(n => n.AdminId == adminId && !n.IsRead);
    }

    public async Task<List<NotificationTriggerConfigResponse>> GetTriggerConfigsAsync()
    {
        var configs = await _db.NotificationTriggerConfigs.ToListAsync();
        var configMap = configs.ToDictionary(c => c.TriggerType);

        var result = AllTriggerTypes.Select(type =>
            configMap.TryGetValue(type, out var c)
                ? MapConfig(c)
                : new NotificationTriggerConfigResponse
                {
                    TriggerType = type,
                    DisplayName = TriggerDisplayNames.GetValueOrDefault(type, type)
                }
        ).ToList();

        result.AddRange(configs
            .Where(c => c.TriggerType.Contains(':'))
            .Select(MapConfig));

        return result;
    }

    public async Task UpdateTriggerConfigAsync(string triggerType, UpdateNotificationTriggerConfigRequest request)
    {
        var config = await _db.NotificationTriggerConfigs.FindAsync(triggerType);
        if (config is null)
        {
            config = new NotificationTriggerConfig { TriggerType = triggerType };
            _db.NotificationTriggerConfigs.Add(config);
        }

        config.EmailEnabled = request.EmailEnabled;
        config.EmailRecipients = JsonSerializer.Serialize(request.EmailRecipients);
        config.EmailSubject = request.EmailSubject;
        config.EmailMessage = request.EmailMessage;
        config.TelegramEnabled = request.TelegramEnabled;
        config.TelegramUserIds = JsonSerializer.Serialize(request.TelegramUserIds);
        config.TelegramGroupEnabled = request.TelegramGroupEnabled;
        config.TelegramMessage = request.TelegramMessage;
        config.SystemEnabled = request.SystemEnabled;
        config.SystemAdminIds = JsonSerializer.Serialize(request.SystemAdminIds);
        config.SystemTitle = request.SystemTitle;
        config.SystemMessage = request.SystemMessage;

        await _db.SaveChangesAsync();
    }

    private async Task SendEmailsAsync(NotificationTriggerConfig config, Dictionary<string, string> context, string fallbackSubject, string? fallbackBody = null)
    {
        var recipients = JsonSerializer.Deserialize<List<string>>(config.EmailRecipients) ?? [];
        if (recipients.Count == 0) return;

        var subject = ApplyTemplate(config.EmailSubject, context).OrDefault(fallbackSubject);
        // The template is written by an admin and may contain HTML, the values come from customers
        var bodyText = ApplyTemplate(config.EmailMessage, context.ToDictionary(v => v.Key, v => WebUtility.HtmlEncode(v.Value)))
            .OrDefault(WebUtility.HtmlEncode(fallbackBody ?? fallbackSubject));
        var htmlBody = bodyText.Replace("\n", "<br/>");

        foreach (var email in recipients)
            await _email.SendRawEmailAsync(email, subject, htmlBody);
    }

    private async Task SendTelegramAsync(NotificationTriggerConfig config, Dictionary<string, string> context, string title, string body)
    {
        if (!config.TelegramEnabled) return;
        // As in e-mails: the template is written by an admin and may contain HTML, the values come from customers
        var text = ApplyTemplate(config.TelegramMessage, context.ToDictionary(v => v.Key, v => TelegramNotifier.E(v.Value)))
            .OrDefault($"🔔 <b>{TelegramNotifier.E(title)}</b>\n{TelegramNotifier.E(body)}");

        var buttons = new List<TelegramButton>();
        if (context.TryGetValue("orderUrl", out var orderUrl))
        {
            buttons.Add(new("Відкрити замовлення", $"ao:{context.GetValueOrDefault("orderNumber")}"));
            buttons.Add(new("В адмінці", Url: orderUrl));
        }
        else if (context.TryGetValue("userUrl", out var userUrl)) buttons.Add(new("В адмінці", Url: userUrl));

        await _telegram.ToChosenAdminsAsync(JsonSerializer.Deserialize<List<string>>(config.TelegramUserIds) ?? [], text, buttons);
    }

    private async Task DispatchAsync(List<long> adminIds, AdminNotification template)
    {
        // Super admin (id=0) is virtual — no DB row, only real-time push
        if (adminIds.Contains(0))
        {
            var superAdminDto = ToDto(new AdminNotification
            {
                Id = 0,
                AdminId = 0,
                TriggerType = template.TriggerType,
                Title = template.Title,
                Body = template.Body,
                EntityType = template.EntityType,
                EntityId = template.EntityId,
                IsRead = false,
                CreatedAt = template.CreatedAt,
            });
            await _push.PushToAdminAsync(0, superAdminDto);
        }

        var dbAdminIds = adminIds.Where(id => id != 0).ToList();
        if (dbAdminIds.Count == 0) return;

        var notifications = dbAdminIds.Select(adminId => new AdminNotification
        {
            AdminId = adminId,
            TriggerType = template.TriggerType,
            Title = template.Title,
            Body = template.Body,
            EntityType = template.EntityType,
            EntityId = template.EntityId,
            IsRead = false,
            CreatedAt = template.CreatedAt
        }).ToList();

        _db.AdminNotifications.AddRange(notifications);
        await _db.SaveChangesAsync();

        foreach (var n in notifications)
            await _push.PushToAdminAsync(n.AdminId, ToDto(n));
    }

    private static string ApplyTemplate(string? template, Dictionary<string, string> vars)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;
        foreach (var (key, value) in vars)
            template = template.Replace($"{{{{{key}}}}}", value);
        return template;
    }

    private static NotificationTriggerConfigResponse MapConfig(NotificationTriggerConfig c) => new()
    {
        TriggerType = c.TriggerType,
        DisplayName = TriggerDisplayNames.GetValueOrDefault(c.TriggerType, c.TriggerType),
        EmailEnabled = c.EmailEnabled,
        EmailRecipients = JsonSerializer.Deserialize<List<string>>(c.EmailRecipients) ?? [],
        EmailSubject = c.EmailSubject,
        EmailMessage = c.EmailMessage,
        TelegramEnabled = c.TelegramEnabled,
        TelegramUserIds = JsonSerializer.Deserialize<List<string>>(c.TelegramUserIds) ?? [],
        TelegramGroupEnabled = c.TelegramGroupEnabled,
        TelegramMessage = c.TelegramMessage,
        SystemEnabled = c.SystemEnabled,
        SystemAdminIds = JsonSerializer.Deserialize<List<long>>(c.SystemAdminIds) ?? [],
        SystemTitle = c.SystemTitle,
        SystemMessage = c.SystemMessage
    };

    private static AdminNotificationDto ToDto(AdminNotification n) => new()
    {
        Id = n.Id,
        TriggerType = n.TriggerType,
        Title = n.Title,
        Body = n.Body,
        EntityType = n.EntityType,
        EntityId = n.EntityId,
        IsRead = n.IsRead,
        CreatedAt = n.CreatedAt
    };
}

internal static class StringExtensions
{
    public static string OrDefault(this string value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value;
}
