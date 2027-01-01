namespace VypusknykPlus.Application.Services;

public record ParcelEmail(
    string FullName, string OrderNumber, string WaybillNumber, string? City, string? Warehouse, string? EstimatedDelivery, decimal Afterpayment, bool SenderPays = false);

public record OrderEmail(string FullName, string OrderNumber, decimal Total, string PaymentSlug, string PaymentName, bool FreeDelivery,
    PaymentRequisites? Requisites = null, string? PickupPlace = null);

public interface IEmailService
{
    Task SendPasswordResetEmailAsync(string toEmail, string fullName, string resetToken);
    /// <summary>After a registration in the Telegram bot: the link sets a password for the site.</summary>
    Task SendTelegramRegistrationEmailAsync(string toEmail, string fullName, string resetToken);
    Task SendOrderConfirmationEmailAsync(string toEmail, OrderEmail order);
    Task SendParcelEmailAsync(string toEmail, ParcelEmail parcel);
    Task SendActivationEmailAsync(string toEmail, string fullName, string verificationToken);
    Task SendRawEmailAsync(string toEmail, string subject, string htmlBody);
}
