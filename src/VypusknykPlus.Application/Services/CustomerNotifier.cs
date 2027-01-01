using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Application.Services;

/// <summary>Tells the buyer about their order: by e-mail when there is an address, in Telegram when they use the bot.</summary>
public interface ICustomerNotifier
{
    Task OrderPlacedAsync(long orderId);
    Task PaymentReceivedAsync(long orderId, long paymentId);
    Task StatusChangedAsync(long orderId, string statusName);
}

public class CustomerNotifier(
    AppDbContext db, IEmailService email, IAppSettingsService appSettings, IOptions<EmailSettings> emailSettings,
    ITelegramNotifier telegram) : ICustomerNotifier
{
    private const string ProductionStatus = "Виробництво";
    public const string ShippedStatus = "Відправлено";

    public static bool WritesAbout(string statusName) => statusName is ProductionStatus or ShippedStatus;

    public async Task OrderPlacedAsync(long orderId)
    {
        var order = await LoadAsync(orderId);
        // The bot has just shown an order made in it
        if (order.Source != OrderSource.Bot)
            await telegram.ToBuyerAsync(order, CustomerEmail.Confirmation, $"✅ Замовлення <b>{order.OrderNumber}</b> прийнято. Сума: {order.Total:0.##} грн.");
        var settings = await appSettings.GetPublicAsync();
        var mail = new OrderEmail(order.Recipient.FullName, order.OrderNumber, order.Total, order.PaymentMethod.Slug,
            Pickup.PaymentName(order)!, order.FreeDelivery, PaymentRequisites.From(settings), Pickup.Is(order) ? Pickup.Place(settings) : null);
        await SendOnceAsync(order, CustomerEmail.Confirmation, to => email.SendOrderConfirmationEmailAsync(to, mail));
    }

    public async Task PaymentReceivedAsync(long orderId, long paymentId)
    {
        var order = await LoadAsync(orderId);
        var payment = order.Payments.FirstOrDefault(p => p.Id == paymentId);
        if (payment is null) return; // entered by mistake and already deleted
        var left = order.Total - order.Payments.Sum(p => p.Amount);
        await telegram.ToBuyerAsync(order, CustomerEmail.Payment(paymentId), $"💳 Отримали оплату за замовлення <b>{order.OrderNumber}</b>: {payment.Amount:0.##} грн. "
            + (left > 0 ? $"Залишилось сплатити {left:0.##} грн." : "Замовлення оплачене повністю."));
        await SendOnceAsync(order, CustomerEmail.Payment(paymentId), to => email.SendRawEmailAsync(to,
            $"Оплату замовлення {order.OrderNumber} отримано — Випускник+", Page(order, PaymentText(order, payment.Amount))));
    }

    public async Task StatusChangedAsync(long orderId, string statusName)
    {
        if (!WritesAbout(statusName)) return;
        var order = await LoadAsync(orderId);

        if (statusName == ProductionStatus)
        {
            var days = ProductionDays(await appSettings.GetPublicAsync());
            await telegram.ToBuyerAsync(order, CustomerEmail.Production,
                $"🎀 Почали виготовляти замовлення <b>{order.OrderNumber}</b>. Орієнтовно, робочих днів: {days}. Напишемо, коли {(Pickup.Is(order) ? "буде готове" : "відправимо")}.");
            var text = ProductionText(order.OrderNumber, days, Pickup.Is(order));
            await SendOnceAsync(order, CustomerEmail.Production, to => email.SendRawEmailAsync(to,
                $"Замовлення {order.OrderNumber} вже виготовляємо — Випускник+", Page(order, text)));
        }
        else if (Pickup.Is(order))
        {
            var place = $"{Pickup.City}, {Pickup.Place(await appSettings.GetPublicAsync())}";
            var left = order.Total - order.Payments.Sum(p => p.Amount);
            await telegram.ToBuyerAsync(order, CustomerEmail.Shipped, $"✅ Замовлення <b>{order.OrderNumber}</b> готове, його можна забирати.\n{TelegramNotifier.E(place)}"
                + (left > 0 ? $"\nДо сплати: {left:0.##} грн." : ""));
            await SendOnceAsync(order, CustomerEmail.Shipped, to => email.SendRawEmailAsync(to,
                $"Замовлення {order.OrderNumber} готове — Випускник+", Page(order, ReadyText(order.OrderNumber, place, left))));
        }
        // With a waybill WaybillService sends its own e-mail with the parcel number
        else if (order.Waybill is null)
        {
            // A number added or corrected later is worth another e-mail
            var kind = order.TrackingNumber is null ? CustomerEmail.Shipped : CustomerEmail.Tracking(order.TrackingNumber);
            await telegram.ToBuyerAsync(order, kind, $"📦 Замовлення <b>{order.OrderNumber}</b> відправлено, {TelegramNotifier.E(order.DeliveryMethod.Name)}."
                + (order.TrackingNumber is null ? "" : $"\nНомер посилки: <code>{TelegramNotifier.E(order.TrackingNumber)}</code>"));
            await SendOnceAsync(order, kind, to => email.SendRawEmailAsync(to,
                $"Замовлення {order.OrderNumber} відправлено — Випускник+", Page(order, ShippedText(order))));
        }
    }

    public static string PaymentText(Order order, decimal amount)
    {
        var paid = order.Payments.Sum(p => p.Amount);
        var required = OrderPayment.Required(order.PaymentMethod.Slug, order.Total);
        var rest = paid >= order.Total ? "Замовлення оплачене повністю."
            : paid < required ? $"До виробництва залишилося сплатити на рахунок <strong>{required - paid:0.##} грн</strong>."
            : $"Решту, <strong>{order.Total - paid:0.##} грн</strong>, ви сплатите {(Pickup.Is(order) ? "" : "накладним платежем ")}при отриманні.";
        return $"""
            <p>Ми отримали вашу оплату за замовлення <strong>{E(order.OrderNumber)}</strong>: <strong>{amount:0.##} грн</strong>.</p>
            <p>{rest}</p>
            """;
    }

    public static string ReadyText(string orderNumber, string place, decimal left) => $"""
        <p>Ваше замовлення <strong>{E(orderNumber)}</strong> готове, його можна забирати.</p>
        <p>Де: {E(place)}</p>
        {(left > 0 ? $"<p>При отриманні сплатіть: <strong>{left:0.##} грн</strong>.</p>" : "")}
        """;

    public static string ProductionText(string orderNumber, string days, bool pickup = false) => $"""
        <p>Ми почали виготовляти ваше замовлення <strong>{E(orderNumber)}</strong>.</p>
        <p>Орієнтовний строк виготовлення, робочих днів: <strong>{days}</strong>. Напишемо вам, коли {(pickup ? "замовлення буде готове" : "відправимо посилку")}.</p>
        """;

    public static string ShippedText(Order order)
    {
        var address = string.Join(", ", new[] { order.Delivery.City, order.Delivery.Warehouse, order.Delivery.PostalCode }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        var to = address == "" ? "" : $"<p>Куди: {E(address)}</p>";
        return $"""
            <p>Ваше замовлення <strong>{E(order.OrderNumber)}</strong> відправлено.</p>
            <p>Служба доставки: {E(order.DeliveryMethod.Name)}</p>
            {to}
            {(order.TrackingNumber is null ? "<p>Номер посилки можна дізнатися в менеджера.</p>" : TrackingText(order))}
            """;
    }

    private static string TrackingText(Order order)
    {
        var number = E(order.TrackingNumber);
        var left = order.Total - order.Payments.Sum(p => p.Amount);
        // A full prepayment is never collected at the branch
        var toPay = OrderPayment.Required(order.PaymentMethod.Slug, order.Total) < order.Total && left > 0
            ? $"<p>При отриманні сплатіть накладним платежем: <strong>{left:0.##} грн</strong>{(order.FreeDelivery ? "" : " і доставку за тарифом перевізника")}.</p>"
            : order.FreeDelivery ? "" : "<p>Доставку ви оплачуєте при отриманні за тарифом перевізника.</p>";
        return $"""
            <p>Номер посилки: <strong>{number}</strong></p>
            <p><a href="https://track.ukrposhta.ua/tracking_UA.html?barcode={number}">Де зараз посилка</a></p>
            {toPay}
            """;
    }

    /// <summary>Working days to make an order, «1–5» or «5» in the season. The same rule as productionDays in shopTerms.ts of the shop.</summary>
    public static string ProductionDays(IReadOnlyDictionary<string, string> settings)
    {
        int Days(string key, int usual) => settings.TryGetValue(key, out var v) && int.TryParse(v, out var days) ? days : usual;
        var peak = settings.GetValueOrDefault("peak_season_mode") == "true";
        var (from, to) = (Days("production_days_from", 1), Days(peak ? "production_days_peak" : "production_days", 5));
        return peak || from < 1 || from >= to ? $"{to}" : $"{from}–{to}";
    }

    private string Page(Order order, string text)
    {
        // Guests have no page of their own that opens on any device
        var link = order.User is { IsGuest: false }
            ? $"""
                <p style="text-align: center; margin: 30px 0;">
                    <a href="{emailSettings.Value.FrontendUrl.TrimEnd('/')}/orders/{order.Id}"
                       style="background-color: #e91e8c; color: white; padding: 12px 30px;
                              text-decoration: none; border-radius: 6px; font-size: 16px;">
                        Переглянути замовлення
                    </a>
                </p>
                """
            : "";
        return $"""
            <div style="font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto;">
                <h2 style="color: #e91e8c;">Випускник+</h2>
                <p>Вітаємо, {E(order.Recipient.FullName)}!</p>
                {text}
                {link}
                <p style="color: #666; font-size: 14px; margin-top: 30px;">
                    Дякуємо за замовлення!<br/>Команда Випускник+
                </p>
            </div>
            """;
    }

    private async Task SendOnceAsync(Order order, string kind, Func<string, Task> send)
    {
        var to = order.ContactEmail;
        if (to is null || await db.CustomerEmails.AnyAsync(e => e.OrderId == order.Id && e.Kind == kind)) return;

        // Saved before sending: the unique index lets only one of two simultaneous calls through
        var record = new CustomerEmail { OrderId = order.Id, Kind = kind, SentAt = DateTime.UtcNow };
        db.CustomerEmails.Add(record);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return; }

        try
        {
            await send(to);
        }
        catch
        {
            db.CustomerEmails.Remove(record);
            await db.SaveChangesAsync();
            throw;
        }
    }

    private Task<Order> LoadAsync(long orderId) => db.Orders.AsNoTracking()
        .Include(o => o.User).Include(o => o.PaymentMethod).Include(o => o.DeliveryMethod)
        .Include(o => o.Payments).Include(o => o.Waybill)
        .FirstAsync(o => o.Id == orderId);

    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
}
