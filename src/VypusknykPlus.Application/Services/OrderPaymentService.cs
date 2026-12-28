using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public interface IOrderPaymentService
{
    Task<OrderPaymentResponse> AddAsync(long orderId, AddOrderPaymentRequest request, string adminName);
    Task DeleteAsync(long orderId, long paymentId);
}

public class OrderPaymentService(AppDbContext db, IBackgroundTaskRunner background) : IOrderPaymentService
{
    private static readonly TimeZoneInfo Kyiv = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");

    public async Task<OrderPaymentResponse> AddAsync(long orderId, AddOrderPaymentRequest request, string adminName)
    {
        // Two admins may record the same transfer at once: the second one sees the first payment
        await using var transaction = await RowLock.BeginAsync(db);
        await RowLock.OrderAsync(db, orderId);
        var order = await db.Orders.Include(o => o.Payments).FirstOrDefaultAsync(o => o.Id == orderId)
            ?? throw new KeyNotFoundException("Замовлення не знайдено");
        await db.EnsureConfirmedAsync(orderId);

        var amount = Math.Round(request.Amount, 2);
        var left = order.Total - order.Payments.Sum(p => p.Amount);
        if (amount <= 0) throw new ArgumentException("Вкажіть суму оплати");
        if (amount > left)
            throw new ArgumentException(left > 0 ? $"Сума більша за залишок: {left:0.##} грн" : "Замовлення вже повністю оплачене");
        if (request.PaidOn > DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Kyiv)))
            throw new ArgumentException("Дата оплати не може бути в майбутньому");
        if (request.PaidOn < new DateOnly(2020, 1, 1)) throw new ArgumentException("Вкажіть дату оплати");
        if (request.Note?.Length > 300) throw new ArgumentException("Нотатка задовга, до 300 символів");

        var payment = new OrderPayment
        {
            OrderId = orderId,
            Amount = amount,
            PaidOn = request.PaidOn,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            AdminName = adminName,
            CreatedAt = DateTime.UtcNow,
        };
        db.OrderPayments.Add(payment);
        await db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();

        if (request.NotifyCustomer)
        {
            var paymentId = payment.Id;
            _ = background.Run("payment email", sp => sp.GetRequiredService<ICustomerNotifier>().PaymentReceivedAsync(orderId, paymentId));
        }
        return Map(payment);
    }

    public async Task DeleteAsync(long orderId, long paymentId)
    {
        var payment = await db.OrderPayments.FirstOrDefaultAsync(p => p.Id == paymentId && p.OrderId == orderId)
            ?? throw new KeyNotFoundException("Оплату не знайдено");
        db.OrderPayments.Remove(payment);
        await db.SaveChangesAsync();
    }

    public static OrderPaymentResponse Map(OrderPayment p) => new()
    {
        Id = p.Id,
        Amount = p.Amount,
        PaidOn = p.PaidOn,
        Note = p.Note,
        AdminName = p.AdminName,
    };
}
