namespace VypusknykPlus.Application.Services;

public record ParcelEmail(
    string FullName, string OrderNumber, string WaybillNumber, string? City, string? Warehouse, string? EstimatedDelivery, decimal Afterpayment);

public interface IEmailService
{
    Task SendPasswordResetEmailAsync(string toEmail, string fullName, string resetToken);
    Task SendOrderConfirmationEmailAsync(string toEmail, string fullName, string orderNumber, decimal total);
    Task SendParcelEmailAsync(string toEmail, ParcelEmail parcel);
    Task SendActivationEmailAsync(string toEmail, string fullName, string verificationToken);
    Task SendRawEmailAsync(string toEmail, string subject, string htmlBody);
}
