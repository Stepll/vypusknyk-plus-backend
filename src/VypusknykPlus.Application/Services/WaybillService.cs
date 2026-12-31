using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Application.Services;

public interface IWaybillService
{
    Task<WaybillResponse> CreateAsync(long orderId, CreateWaybillRequest request);
    Task DeleteAsync(long orderId);
    Task<byte[]> GetLabelAsync(long orderId);
    Task<WaybillResponse> RefreshAsync(long orderId);
    /// <summary>Updates every parcel still on its way and moves its order to the matching status.</summary>
    Task RefreshAllAsync(CancellationToken ct = default);
}

public partial class WaybillService(
    AppDbContext db, INovaPoshtaService novaPoshta, IAdminService admin,
    IBackgroundTaskRunner background, ILogger<WaybillService> logger, ITelegramNotifier telegram) : IWaybillService
{
    private const string ShippedStatus = "Відправлено";
    private const string DeliveredStatus = "Доставлено";
    private const int TrackingBatch = 100; // Nova Poshta's limit per request

    // Nova Poshta tracking codes
    private static readonly int[] InTransit = [4, 41, 5, 6, 7, 8, 12, 101, 104];
    private static readonly int[] Received = [9, 10, 11, 106];
    private static readonly int[] Refused = [102, 103, 105];
    private static readonly int[] Removed = [2, 3];
    // 9 is not here: with money on delivery the parcel still changes to 10 and 11
    private static readonly int[] Closed = [2, 11, 102, 103, 105, 106];

    public async Task<WaybillResponse> CreateAsync(long orderId, CreateWaybillRequest r)
    {
        var order = await db.Orders.Include(o => o.DeliveryMethod).Include(o => o.Waybill)
            .FirstOrDefaultAsync(o => o.Id == orderId) ?? throw new KeyNotFoundException("Замовлення не знайдено");

        await db.EnsureConfirmedAsync(orderId);
        if (order.DeliveryMethod.Slug != "nova-poshta") throw new ArgumentException("Це замовлення не для Нової Пошти");
        if (order.Waybill is not null) throw new ArgumentException($"Накладна вже створена: {order.Waybill.Number}");
        Validate(r);
        r.SenderPays ??= order.FreeDelivery;

        var created = await novaPoshta.CreateWaybillAsync(r, order.OrderNumber);
        var waybill = new OrderWaybill
        {
            OrderId = order.Id,
            DocumentRef = created.Ref,
            Number = created.Number,
            DeliveryCost = created.Cost,
            EstimatedDelivery = created.EstimatedDelivery,
            SenderPays = r.SenderPays.Value,
            Afterpayment = r.Afterpayment,
            Status = "Накладну створено",
            CreatedAt = DateTime.UtcNow,
        };
        db.OrderWaybills.Add(waybill);

        order.Delivery.City = r.City;
        order.Delivery.Warehouse = r.Warehouse;
        order.Delivery.CityRef = r.CityRef.ToString();
        order.Delivery.WarehouseRef = r.WarehouseRef.ToString();
        order.UpdatedAt = DateTime.UtcNow;

        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
        {
            // Most likely two admins pressed the button together. Do not leave a waybill nobody can see.
            logger.LogError(ex, "Waybill {Number} for order {OrderId} was not saved, removing it", created.Number, orderId);
            await novaPoshta.DeleteWaybillAsync(created.Ref);
            throw new ArgumentException("Не вдалося зберегти накладну. Оновіть сторінку: можливо, її вже створив інший адмін");
        }

        return Map(waybill)!;
    }

    public async Task DeleteAsync(long orderId)
    {
        var waybill = await FindAsync(orderId);
        await ApplyStatusesAsync([waybill], default);
        if (InTransit.Contains(waybill.StatusCode) || Received.Contains(waybill.StatusCode))
            throw new ArgumentException("Посилка вже у Нової Пошти, накладну видалити не можна");

        if (!Removed.Contains(waybill.StatusCode)) await novaPoshta.DeleteWaybillAsync(waybill.DocumentRef);
        db.OrderWaybills.Remove(waybill);
        await db.SaveChangesAsync();
    }

    public async Task<byte[]> GetLabelAsync(long orderId) =>
        await novaPoshta.GetLabelAsync((await FindAsync(orderId)).Number);

    public async Task<WaybillResponse> RefreshAsync(long orderId)
    {
        var waybill = await FindAsync(orderId);
        await ApplyStatusesAsync([waybill], default);
        return Map(waybill)!;
    }

    public async Task RefreshAllAsync(CancellationToken ct = default)
    {
        var since = DateTime.UtcNow.AddDays(-60);
        var active = await db.OrderWaybills
            .Where(w => w.CreatedAt > since && !Closed.Contains(w.StatusCode) && !(w.StatusCode == 9 && w.Afterpayment == 0))
            .ToListAsync(ct);

        foreach (var batch in active.Chunk(TrackingBatch))
            await ApplyStatusesAsync(batch, ct);
    }

    private async Task ApplyStatusesAsync(IReadOnlyCollection<OrderWaybill> waybills, CancellationToken ct)
    {
        if (waybills.Count == 0) return;
        var statuses = (await novaPoshta.TrackAsync(waybills.Select(w => w.Number).ToList(), ct)).ToDictionary(s => s.Number);

        var refused = new List<OrderWaybill>();
        var shipped = new List<OrderWaybill>();
        foreach (var w in waybills)
        {
            if (!statuses.TryGetValue(w.Number, out var s)) continue;
            // A new waybill is reported as "not found" until the parcel is handed over
            if (s.Code == 3 && w.StatusCode == 1) continue;
            if (Refused.Contains(s.Code) && !Refused.Contains(w.StatusCode)) refused.Add(w);
            w.StatusCode = s.Code;
            w.Status = s.Text.Length > 300 ? s.Text[..300] : s.Text;
            w.StatusUpdatedAt = DateTime.UtcNow;
            if (InTransit.Contains(s.Code) && w.CustomerNotifiedAt is null)
            {
                w.CustomerNotifiedAt = DateTime.UtcNow;
                shipped.Add(w);
            }
        }
        await db.SaveChangesAsync(ct);

        foreach (var w in waybills)
        {
            var target = Received.Contains(w.StatusCode) ? DeliveredStatus
                : InTransit.Contains(w.StatusCode) ? ShippedStatus : null;
            if (target is not null) await AdvanceOrderAsync(w.OrderId, target, ct);
        }

        // After the statuses are saved, so that a mail problem cannot affect tracking
        foreach (var w in shipped) await NotifyCustomerAsync(w, ct);
        foreach (var w in refused) await NotifyRefusedAsync(w, ct);
    }

    private async Task NotifyCustomerAsync(OrderWaybill w, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().Include(o => o.User).FirstAsync(o => o.Id == w.OrderId, ct);
        await telegram.ToBuyerAsync(order, $"parcel:{w.Number}", $"📦 Замовлення <b>{order.OrderNumber}</b> вже в дорозі, Нова Пошта.\nНомер посилки: <code>{w.Number}</code>"
            + (w.EstimatedDelivery is { } date ? $"\nОрієнтовна доставка: {TelegramNotifier.E(date)}" : ""));
        var email = order.ContactEmail;
        if (email is null)
        {
            w.CustomerNotifiedAt = null;
            await db.SaveChangesAsync(ct);
            return;
        }

        var id = w.Id;
        var parcel = new ParcelEmail(order.Recipient.FullName, order.OrderNumber, w.Number, order.Delivery.City, order.Delivery.Warehouse, w.EstimatedDelivery, w.Afterpayment, w.SenderPays);
        _ = background.Run("parcel email", async sp =>
        {
            try
            {
                await sp.GetRequiredService<IEmailService>().SendParcelEmailAsync(email, parcel);
            }
            catch
            {
                // The next tracking round tries again
                var scoped = sp.GetRequiredService<AppDbContext>();
                var failed = await scoped.OrderWaybills.FirstOrDefaultAsync(x => x.Id == id);
                if (failed is not null) failed.CustomerNotifiedAt = null;
                await scoped.SaveChangesAsync();
                throw;
            }
        });
    }

    private async Task NotifyRefusedAsync(OrderWaybill w, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().FirstAsync(o => o.Id == w.OrderId, ct);
        var context = new Dictionary<string, string>
        {
            ["orderNumber"] = order.OrderNumber,
            ["customerName"] = order.Recipient.FullName,
            ["customerPhone"] = order.Recipient.Phone,
            ["total"] = order.Total.ToString("F2"),
            ["waybillNumber"] = w.Number,
            ["parcelStatus"] = w.Status,
        };
        var orderId = w.OrderId;
        _ = background.Run("parcel refused notification", sp => sp.GetRequiredService<INotificationService>().OnParcelRefusedAsync(orderId, context));
    }

    // Only forward: a status set by hand further along, or a final one, stays
    private async Task AdvanceOrderAsync(long orderId, string targetName, CancellationToken ct)
    {
        var target = await db.OrderStatuses.AsNoTracking().FirstOrDefaultAsync(s => s.Name == targetName, ct);
        var current = await db.Orders.Where(o => o.Id == orderId).Select(o => o.OrderStatus).AsNoTracking().FirstOrDefaultAsync(ct);
        if (target is null || current is null || current.IsFinal || current.SortOrder >= target.SortOrder) return;
        await admin.UpdateOrderStatusAsync(orderId, targetName, "Нова Пошта");
    }

    private async Task<OrderWaybill> FindAsync(long orderId) =>
        await db.OrderWaybills.FirstOrDefaultAsync(w => w.OrderId == orderId)
        ?? throw new KeyNotFoundException("Для цього замовлення немає накладної");

    private static void Validate(CreateWaybillRequest r)
    {
        // Nova Poshta issues parcels by document, so names must be in Ukrainian
        if (!UkrainianName().IsMatch(r.LastName.Trim()) || !UkrainianName().IsMatch(r.FirstName.Trim())
            || (!string.IsNullOrWhiteSpace(r.MiddleName) && !UkrainianName().IsMatch(r.MiddleName.Trim())))
            throw new ArgumentException("Прізвище та ім'я отримувача мають бути українською");
        if (!Phone().IsMatch(r.Phone)) throw new ArgumentException("Телефон має бути у форматі +380XXXXXXXXX");
        if (r.CityRef == Guid.Empty || r.WarehouseRef == Guid.Empty) throw new ArgumentException("Оберіть місто й відділення зі списку");
        if (r.Weight is < 0.1m or > 30) throw new ArgumentException("Вага має бути від 0,1 до 30 кг");
        if (new[] { r.Length, r.Width, r.Height }.Any(x => x is < 1 or > 120)) throw new ArgumentException("Розміри мають бути від 1 до 120 см");
        if (r.Afterpayment < 0) throw new ArgumentException("Післяплата не може бути від'ємною");
        if (r.DeclaredValue < 1) throw new ArgumentException("Вкажіть оголошену вартість");
        if (string.IsNullOrWhiteSpace(r.Description)) throw new ArgumentException("Вкажіть опис відправлення");
    }

    public static WaybillResponse? Map(OrderWaybill? w) => w is null ? null : new()
    {
        Number = w.Number,
        DeliveryCost = w.DeliveryCost,
        SenderPays = w.SenderPays,
        Afterpayment = w.Afterpayment,
        EstimatedDelivery = w.EstimatedDelivery,
        StatusCode = w.StatusCode,
        Status = w.Status,
        StatusUpdatedAt = w.StatusUpdatedAt,
        CustomerNotifiedAt = w.CustomerNotifiedAt,
        CreatedAt = w.CreatedAt,
    };

    [GeneratedRegex(@"^[А-ЩЬЮЯЄІЇҐа-щьюяєіїґ'’ʼ\- ]{2,50}$", RegexOptions.CultureInvariant)]
    private static partial Regex UkrainianName();

    [GeneratedRegex(@"^\+380\d{9}$")]
    private static partial Regex Phone();
}
