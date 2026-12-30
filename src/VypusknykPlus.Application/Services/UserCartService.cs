using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public interface IUserCartService
{
    Task<JsonElement> GetAsync(long userId);
    Task SaveAsync(long userId, JsonElement items);
}

/// <summary>
/// Stores the cart as the client sent it. Prices inside are never trusted:
/// OrderPricingService recalculates them for quotes and orders.
/// </summary>
public class UserCartService(AppDbContext db) : IUserCartService
{
    public async Task<JsonElement> GetAsync(long userId)
    {
        var json = await db.UserCarts.Where(c => c.UserId == userId).Select(c => c.ItemsJson).FirstOrDefaultAsync();
        using var doc = JsonDocument.Parse(json ?? "[]");
        return doc.RootElement.Clone();
    }

    public async Task SaveAsync(long userId, JsonElement items)
    {
        if (items.ValueKind != JsonValueKind.Array)
            throw new ArgumentException("Кошик має бути списком товарів");

        var json = items.GetRawText();
        var cart = await db.UserCarts.FindAsync(userId);
        if (cart is null)
        {
            var added = db.UserCarts.Add(new UserCart { UserId = userId, ItemsJson = json, UpdatedAt = DateTime.UtcNow });
            try
            {
                await db.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException)
            {
                // Another request of the same buyer has just created the cart: change that one
                added.State = EntityState.Detached;
                cart = await db.UserCarts.FindAsync(userId);
                if (cart is null) throw;
            }
        }

        cart.ItemsJson = json;
        cart.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }
}
