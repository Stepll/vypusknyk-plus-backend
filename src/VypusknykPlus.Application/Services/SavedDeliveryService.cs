using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Account;
using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Services;

public interface ISavedDeliveryService
{
    /// <summary>What the buyer has saved, else the delivery of their last order, else null.</summary>
    Task<SavedDeliveryResponse?> GetAsync(long userId);
    Task<SavedDeliveryResponse> SaveAsync(long userId, SaveDeliveryRequest request);
    Task RemoveAsync(long userId);
}

public class SavedDeliveryService(AppDbContext db) : ISavedDeliveryService
{
    public async Task<SavedDeliveryResponse?> GetAsync(long userId)
    {
        var saved = await db.Users.Where(u => u.Id == userId).Select(u => u.SavedDelivery).FirstOrDefaultAsync();
        if (saved is not null) return new(saved, true);

        var last = await db.Orders.AsNoTracking().Include(o => o.DeliveryMethod)
            .Where(o => o.UserId == userId)
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync();
        return last is null ? null : new(new SavedDelivery
        {
            FullName = last.Recipient.FullName,
            Phone = last.Recipient.Phone ?? string.Empty,
            Method = last.DeliveryMethod?.Slug ?? string.Empty,
            City = last.Delivery.City,
            CityRef = last.Delivery.CityRef,
            Warehouse = last.Delivery.Warehouse,
            WarehouseRef = last.Delivery.WarehouseRef,
            PostalCode = last.Delivery.PostalCode
        }, false);
    }

    public async Task<SavedDeliveryResponse> SaveAsync(long userId, SaveDeliveryRequest request)
    {
        var (to, delivery) = (request.Recipient, request.Delivery);
        var novaPoshta = delivery.Method == "nova-poshta";
        var saved = new SavedDelivery
        {
            FullName = to.FullName.Trim(),
            Phone = PhoneNumber.Normalize(to.Phone) ?? string.Empty,
            Method = delivery.Method,
            City = delivery.City?.Trim(),
            SettlementRef = novaPoshta ? request.SettlementRef?.ToString() : null,
            CityRef = novaPoshta ? delivery.CityRef?.ToString() : null,
            Warehouse = novaPoshta ? delivery.Warehouse?.Trim() : null,
            WarehouseRef = novaPoshta ? delivery.WarehouseRef?.ToString() : null,
            PostalCode = novaPoshta ? null : delivery.PostalCode
        };
        await SetAsync(userId, saved);
        return new(saved, true);
    }

    public Task RemoveAsync(long userId) => SetAsync(userId, null);

    private async Task SetAsync(long userId, SavedDelivery? delivery)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new KeyNotFoundException("Користувача не знайдено");
        user.SavedDelivery = delivery;
        user.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }
}
