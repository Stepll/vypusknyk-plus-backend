using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

/// <summary>Where an order came from. Set by the server only, never taken from a request.</summary>
public static class OrderSource
{
    public const string Site = "site";
    /// <summary>An AI assistant. Such an order is a draft until a person confirms it.</summary>
    public const string Agent = "agent";
    public const string Bot = "bot";
    public const string Admin = "admin";

    public static readonly string[] All = [Site, Agent, Bot, Admin];
}

/// <summary>
/// A draft is an order nobody has confirmed yet (OrderStatus.IsDraft). It is not produced, paid, shipped
/// or counted in statistics, and nobody is written to about it.
/// </summary>
public static class OrderDrafts
{
    // Not through o.OrderStatus: its query filter would also hide orders whose status was deleted
    public static IQueryable<Order> Confirmed(this IQueryable<Order> orders, AppDbContext db) =>
        orders.Where(o => !db.OrderStatuses.Any(s => s.Id == o.StatusId && s.IsDraft));

    public static IQueryable<OrderItem> Confirmed(this IQueryable<OrderItem> items, AppDbContext db) =>
        items.Where(i => !db.OrderStatuses.Any(s => s.Id == i.Order.StatusId && s.IsDraft));

    public static async Task EnsureConfirmedAsync(this AppDbContext db, long orderId)
    {
        if (await db.Orders.AnyAsync(o => o.Id == orderId && db.OrderStatuses.Any(s => s.Id == o.StatusId && s.IsDraft)))
            throw new ArgumentException("Це чернетка від AI-помічника. Спершу підтвердіть замовлення");
    }
}
