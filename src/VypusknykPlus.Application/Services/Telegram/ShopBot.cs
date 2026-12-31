using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.DTOs.Chat;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services.Assistant;

namespace VypusknykPlus.Application.Services.Telegram;

public class BotOrderRequest
{
    public List<AssistantItem>? Items { get; set; }
    public AssistantDelivery? Delivery { get; set; }
    public string? FullName { get; set; }
    public string? Phone { get; set; }
    public string? Payment { get; set; }
    public string? Email { get; set; }
    public string? Comment { get; set; }
    /// <summary>The sum the buyer has just confirmed.</summary>
    public decimal? ExpectedTotal { get; set; }
}

/// <param name="ToPay">What has to be on the account before production, 0 when nothing.</param>
/// <param name="Requisites">Null when there is nothing to pay or a manager sends them.</param>
public record BotOrder(OrderResponse Order, decimal ToPay, BotRequisites? Requisites, string? PageUrl);
public record BotRequisites(string Recipient, string Iban, string TaxId, string Bank, string Purpose, bool IsTest);
public record BotFileRequest(string? FileId, string? Kind);
public record BotChatRequest(string? Text, string? FileId, string? Kind);
public record BotStatusRequest(string? Status, bool Confirmed);
public record BotPaymentRequest(decimal Amount, string? Note, bool NotifyCustomer);

/// <summary>What the Telegram bot does for buyers and admins. Counting and rules are the same as on the site: they live in the shared services.</summary>
public class ShopBot(AppDbContext db, TelegramAccounts accounts, ShopAssistant assistant, IOrderService orders, IOrderPaymentService payments, IAppSettingsService appSettings,
    IChatService chat, IChatRelay relay, ITelegramNotifier telegram, AttemptLimiter attempts, ICurrentAdminProvider current,
    Microsoft.Extensions.Options.IOptions<EmailSettings> addresses)
{
    // ─── Buyers ───────────────────────────────────────────────────────────────

    public async Task<BotOrder> CreateOrderAsync(long telegramId, BotOrderRequest request)
    {
        var account = await accounts.GetAsync(telegramId);
        if (!attempts.TryAdd("telegram-order", telegramId.ToString(), 10, TimeSpan.FromHours(1))) throw new TooManyRequestsException();
        var (order, _) = await assistant.BuildOrderAsync(request.Items, request.Delivery, request.FullName, request.Phone, request.Payment, request.Email, request.Comment);
        order.GuestToken = account.GuestToken;
        order.ExpectedTotal = request.ExpectedTotal;
        var created = await orders.CreateAsync(BuyerId(account), order, OrderSource.Bot);
        return await WithPaymentAsync(await OwnAsync(account, created.Id), account); // with the name of the status, which a new order does not have
    }

    public async Task<List<OrderResponse>> OrdersAsync(long telegramId) => await OrdersAsync(await accounts.GetAsync(telegramId));

    // Made in the bot without an account, connected one by one on the site, and everything from the account
    private async Task<List<OrderResponse>> OrdersAsync(TelegramAccount account)
    {
        var found = (await orders.GetGuestOrdersAsync(account.GuestToken, account.TelegramId)).Items;
        if (BuyerId(account) is { } id) found = [.. found, .. (await orders.GetUserOrdersAsync(id)).Items];
        return found.DistinctBy(o => o.Id).OrderByDescending(o => o.Date).ToList();
    }

    public async Task<BotOrder> OrderAsync(long telegramId, long orderId)
    {
        var account = await accounts.GetAsync(telegramId);
        return await WithPaymentAsync(await OwnAsync(account, orderId), account);
    }

    public async Task PaymentProofAsync(long telegramId, long orderId, BotFileRequest file, ChatUpload? upload = null)
    {
        var account = await accounts.GetAsync(telegramId);
        var order = await OwnAsync(account, orderId);
        var sent = FileOf(file.FileId, file.Kind) ?? throw new ArgumentException("Надішліть фото або файл з квитанцією");
        if (!attempts.TryAdd("telegram-chat", telegramId.ToString(), 20, TimeSpan.FromMinutes(1))) throw new TooManyRequestsException();

        var userId = await accounts.ChatUserAsync(account);
        var conversation = await chat.GetOrCreateConversationAsync(userId);
        await relay.NoteAsync(conversation.Id, userId, $"Квитанція про оплату замовлення {order.OrderNumber}{(upload is null ? " (файл у Telegram-боті)" : "")}", upload);
        await telegram.ToAdminsAsync("orders",
            $"💳 <b>Квитанція: {order.OrderNumber}</b>\n{TelegramNotifier.E(order.Recipient.FullName)}, {TelegramNotifier.E(order.Recipient.Phone)}\n"
            + $"Сума {order.Total:0.##} грн, оплачено {order.PaidAmount:0.##} грн\nПеревірте надходження на рахунку, перш ніж записати оплату.",
            [new("Записати оплату", $"ap:{order.OrderNumber}"), new("Замовлення", $"ao:{order.OrderNumber}"), new("Відповісти", $"ac:{conversation.Id}")], sent);
    }

    public async Task WriteAsync(long telegramId, BotChatRequest request, ChatUpload? upload = null)
    {
        var account = await accounts.GetAsync(telegramId);
        if (!attempts.TryAdd("telegram-chat", telegramId.ToString(), 20, TimeSpan.FromMinutes(1)))
            throw new TooManyRequestsException("Забагато повідомлень. Зачекайте хвилину");
        var file = FileOf(request.FileId, request.Kind);
        var text = string.IsNullOrWhiteSpace(request.Text) ? "" : request.Text.Trim();
        if (file is not null && upload is null) text = $"{text}\n[{(file.Kind == "photo" ? "Фото" : "Файл")} у Telegram-боті]".Trim();
        var userId = await accounts.ChatUserAsync(account);
        await relay.SendAsync((await chat.GetOrCreateConversationAsync(userId)).Id, ChatSenderType.User, userId, text, upload, file);
    }

    // ─── Admins ───────────────────────────────────────────────────────────────

    public async Task<object> RecordPaymentAsync(string number, BotPaymentRequest request)
    {
        number = OrderCode.Normalize(number);
        var id = await db.Orders.Where(o => o.OrderNumber == number).Select(o => (long?)o.Id).FirstOrDefaultAsync()
            ?? throw new KeyNotFoundException("Замовлення не знайдено");
        var payment = await payments.AddAsync(id, new AddOrderPaymentRequest
        {
            Amount = request.Amount, PaidOn = KyivTime.Today, Note = request.Note, NotifyCustomer = request.NotifyCustomer,
        }, current.GetCurrent().AdminName);
        return new { payment.Amount };
    }

    public Task<List<string>> StatusesAsync() =>
        db.OrderStatuses.Where(s => s.IsActive && !s.IsDraft).OrderBy(s => s.SortOrder).Select(s => s.Name).ToListAsync();

    public async Task<List<ChatConversationListItem>> ChatsAsync() => (await chat.GetConversationsAsync()).Where(c => c.LastMessage is not null).Take(10).ToList();

    public async Task<object> ChatAsync(long conversationId)
    {
        var conversation = await chat.GetConversationSummaryAsync(conversationId);
        return new { conversation, messages = (await chat.GetMessagesAsync(conversationId)).TakeLast(10) };
    }

    public async Task<object> AnswerAsync(long conversationId, BotChatRequest request, ChatUpload? upload = null)
    {
        // Without the content the buyer would not see the file on the site
        var file = upload is null ? null : FileOf(request.FileId, request.Kind);
        var sent = await relay.SendAsync(conversationId, ChatSenderType.Admin, current.GetCurrent().AdminId ?? 0, request.Text, upload, file);
        await chat.MarkMessagesReadAsync(conversationId, ChatSenderType.Admin);
        return new { sent.InTelegram };
    }

    // ─── Small things ─────────────────────────────────────────────────────────

    private static long? BuyerId(TelegramAccount account) => account.User is { IsGuest: false } user ? user.Id : null;

    private async Task<OrderResponse> OwnAsync(TelegramAccount account, long orderId) =>
        (await OrdersAsync(account)).Find(o => o.Id == orderId) ?? throw new KeyNotFoundException("Замовлення не знайдено серед ваших");

    private async Task<BotOrder> WithPaymentAsync(OrderResponse order, TelegramAccount account)
    {
        var finished = await db.OrderStatuses.AnyAsync(s => s.Name == order.Status && s.IsFinal);
        var toPay = finished ? 0 : Math.Max(0, order.RequiredPrepayment - order.PaidAmount);
        var found = toPay > 0 ? PaymentRequisites.From(await appSettings.GetPublicAsync()) : null;
        return new(order, toPay, found is null ? null : new(found.Recipient, found.Iban, found.TaxId, found.Bank, PaymentRequisites.Purpose(order.OrderNumber), found.IsTest),
            BuyerId(account) is null ? null : $"{addresses.Value.FrontendUrl.TrimEnd('/')}/orders/{order.Id}");
    }

    private static TelegramFile? FileOf(string? id, string? kind) => string.IsNullOrWhiteSpace(id) ? null
        : id.Length <= 300 && kind is ("photo" or "document") ? new(id, kind) : throw new ArgumentException("Можна надіслати фото або файл");
}
