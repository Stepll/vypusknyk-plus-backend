using System.Net;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public class EmailService : IEmailService
{
    private readonly EmailSettings _settings;
    private readonly ILogger<EmailService> _logger;

    public EmailService(IOptions<EmailSettings> settings, ILogger<EmailService> logger)
    {
        _settings = settings.Value;
        _logger = logger;
    }

    public async Task SendPasswordResetEmailAsync(string toEmail, string fullName, string resetToken)
    {
        var resetUrl = $"{_settings.FrontendUrl}/reset-password?token={Uri.EscapeDataString(resetToken)}";

        await SendEmailAsync(toEmail, "Відновлення пароля — Випускник+", ResetBody(fullName, resetUrl));

        _logger.LogInformation("Password reset email sent");
    }

    public static string ResetBody(string fullName, string resetUrl) => $"""
            <div style="font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto;">
                <h2 style="color: #e91e8c;">Випускник+</h2>
                <p>{Greeting(fullName)}</p>
                <p>Ви отримали цей лист, тому що запросили відновлення пароля.</p>
                <p>Натисніть кнопку нижче, щоб встановити новий пароль:</p>
                <p style="text-align: center; margin: 30px 0;">
                    <a href="{resetUrl}"
                       style="background-color: #e91e8c; color: white; padding: 12px 30px;
                              text-decoration: none; border-radius: 6px; font-size: 16px;">
                        Відновити пароль
                    </a>
                </p>
                <p style="color: #666; font-size: 14px;">
                    Посилання дійсне протягом 1 години. Якщо ви не запитували відновлення пароля, проігноруйте цей лист.
                </p>
            </div>
            """;

    public async Task SendTelegramRegistrationEmailAsync(string toEmail, string fullName, string resetToken) =>
        await SendEmailAsync(toEmail, "Пароль для сайту — Випускник+",
            TelegramRegistrationBody(fullName, $"{_settings.FrontendUrl}/reset-password?token={Uri.EscapeDataString(resetToken)}"));

    public static string TelegramRegistrationBody(string fullName, string url) => $"""
            <div style="font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto;">
                <h2 style="color: #e91e8c;">Випускник+</h2>
                <p>{Greeting(fullName)}</p>
                <p>У нашому Telegram-боті створили акаунт із цією адресою. Щоб заходити в нього і на сайті, придумайте пароль:</p>
                <p style="text-align: center; margin: 30px 0;">
                    <a href="{url}"
                       style="background-color: #e91e8c; color: white; padding: 12px 30px;
                              text-decoration: none; border-radius: 6px; font-size: 16px;">
                        Встановити пароль
                    </a>
                </p>
                <p style="color: #666; font-size: 14px;">
                    Посилання дійсне 24 години. <strong>Якщо це були не ви, не відкривайте його</strong>: акаунтом користується той, хто його створив у Telegram.
                </p>
            </div>
            """;

    // Names are typed by customers and can be empty
    public static string Greeting(string? fullName) =>
        string.IsNullOrWhiteSpace(fullName) ? "Вітаємо!" : $"Вітаємо, {WebUtility.HtmlEncode(fullName.Trim())}!";

    public async Task SendOrderConfirmationEmailAsync(string toEmail, OrderEmail order)
    {
        await SendEmailAsync(toEmail, $"Замовлення {order.OrderNumber} прийнято — Випускник+", OrderBody(order));

        _logger.LogInformation("Order confirmation email sent, order {OrderNumber}", order.OrderNumber);
    }

    public static string OrderBody(OrderEmail o)
    {
        var prepayment = OrderPayment.Required(o.PaymentSlug, o.Total);
        var requisites = o.Requisites?.ToHtml(o.OrderNumber) ?? "<p>Реквізити надішле менеджер, коли підтвердить замовлення.</p>";
        var note = o.PaymentSlug switch
        {
            PaymentMethod.Prepay50 => $"<p>Передоплата: <strong>{prepayment:0.##} грн</strong>, решта {o.Total - prepayment:0.##} грн {(o.PickupPlace is null ? "накладним платежем " : "")}при отриманні.</p>{requisites}",
            PaymentMethod.Prepay100 => requisites,
            _ => "",
        };
        var delivery = o.PickupPlace is { } place ? $"<p>Самовивіз: {Pickup.City}, {WebUtility.HtmlEncode(place)}</p>"
            : o.FreeDelivery ? "<p>Доставка: <strong>безкоштовно</strong></p>" : "";

        return $"""
            <div style="font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto;">
                <h2 style="color: #e91e8c;">Випускник+</h2>
                <p>Вітаємо, {WebUtility.HtmlEncode(o.FullName)}!</p>
                <p>Ваше замовлення <strong>{o.OrderNumber}</strong> прийнято.</p>
                <p>Сума: <strong>{o.Total:0.##} грн</strong></p>
                {delivery}
                <p>Оплата: {WebUtility.HtmlEncode(o.PaymentName)}</p>
                {note}
                <p>Ми повідомимо вас, коли замовлення буде готове{(o.PickupPlace is null ? " до відправки" : " і його можна буде забрати")}.</p>
                <p style="color: #666; font-size: 14px; margin-top: 30px;">
                    Дякуємо за замовлення!<br/>Команда Випускник+
                </p>
            </div>
            """;
    }

    public async Task SendParcelEmailAsync(string toEmail, ParcelEmail parcel)
    {
        await SendEmailAsync(toEmail, $"Замовлення {parcel.OrderNumber} відправлено — Випускник+", ParcelBody(parcel));

        _logger.LogInformation("Parcel email sent, order {OrderNumber}", parcel.OrderNumber);
    }

    public static string ParcelBody(ParcelEmail p)
    {
        // Names and addresses come from the customer
        static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

        var address = string.Join(", ", new[] { p.City, p.Warehouse }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var date = string.IsNullOrEmpty(p.EstimatedDelivery) ? "" : $"<p>Орієнтовна дата прибуття: <strong>{E(p.EstimatedDelivery)}</strong></p>";
        var payment = (p.Afterpayment > 0, p.SenderPays) switch
        {
            (true, false) => $"<p>При отриманні потрібно сплатити <strong>{p.Afterpayment:0.##} грн</strong> за замовлення, а також доставку і комісію Нової Пошти за переказ.</p>",
            (true, true) => $"<p>При отриманні потрібно сплатити <strong>{p.Afterpayment:0.##} грн</strong> за замовлення і комісію Нової Пошти за переказ. Доставка безкоштовна.</p>",
            (false, false) => "<p>Замовлення оплачене. При отриманні потрібно сплатити лише доставку Нової Пошти.</p>",
            (false, true) => "<p>Замовлення оплачене, доставка безкоштовна. При отриманні нічого платити не потрібно.</p>",
        };

        return $"""
            <div style="font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto;">
                <h2 style="color: #e91e8c;">Випускник+</h2>
                <p>Вітаємо, {E(p.FullName)}!</p>
                <p>Ваше замовлення <strong>{E(p.OrderNumber)}</strong> вже в дорозі.</p>
                <p>Номер посилки Нової Пошти: <strong>{E(p.WaybillNumber)}</strong></p>
                <p>Куди: {E(address)}</p>
                {date}
                {payment}
                <p style="text-align: center; margin: 30px 0;">
                    <a href="https://novaposhta.ua/tracking/{E(p.WaybillNumber)}"
                       style="background-color: #e91e8c; color: white; padding: 12px 30px;
                              text-decoration: none; border-radius: 6px; font-size: 16px;">
                        Відстежити посилку
                    </a>
                </p>
                <p style="color: #666; font-size: 14px; margin-top: 30px;">
                    Дякуємо за замовлення!<br/>Команда Випускник+
                </p>
            </div>
            """;
    }

    public async Task SendActivationEmailAsync(string toEmail, string fullName, string verificationToken)
    {
        var verifyUrl = $"{_settings.FrontendUrl}/verify-email?token={Uri.EscapeDataString(verificationToken)}";

        await SendEmailAsync(toEmail, "Підтвердження email — Випускник+", ActivationBody(fullName, verifyUrl));

        _logger.LogInformation("Activation email sent");
    }

    public static string ActivationBody(string fullName, string verifyUrl) => $"""
            <div style="font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto;">
                <h2 style="color: #e91e8c;">Випускник+</h2>
                <p>{Greeting(fullName)}</p>
                <p>Дякуємо за реєстрацію. Для активації акаунту підтвердіть свою електронну адресу:</p>
                <p style="text-align: center; margin: 30px 0;">
                    <a href="{verifyUrl}"
                       style="background-color: #e91e8c; color: white; padding: 12px 30px;
                              text-decoration: none; border-radius: 6px; font-size: 16px;">
                        Підтвердити email
                    </a>
                </p>
                <p style="color: #666; font-size: 14px;">
                    Посилання дійсне 24 години. Якщо ви не реєструвалися — проігноруйте цей лист.
                </p>
                <p style="color: #666; font-size: 14px; margin-top: 30px;">
                    З повагою,<br/>Команда Випускник+
                </p>
            </div>
            """;

    public Task SendRawEmailAsync(string toEmail, string subject, string htmlBody)
        => SendEmailAsync(toEmail, subject, htmlBody);

    private async Task SendEmailAsync(string toEmail, string subject, string htmlBody)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_settings.FromName, _settings.FromEmail));
        message.To.Add(MailboxAddress.Parse(toEmail));
        message.Subject = subject;

        message.Body = new TextPart("html") { Text = htmlBody };

        using var client = new SmtpClient();
        await client.ConnectAsync(_settings.SmtpHost, _settings.SmtpPort, SecureSocketOptions.StartTls);
        await client.AuthenticateAsync(_settings.SmtpUser, _settings.SmtpPassword);
        await client.SendAsync(message);
        await client.DisconnectAsync(true);
    }
}
