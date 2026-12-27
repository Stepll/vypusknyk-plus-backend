using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace VypusknykPlus.Application.Data;

/// <summary>
/// Makes parallel requests about the same row wait for each other: check and write become one step.
/// The lock lives until the transaction ends. Rows are always locked in the order user, promo code, order.
/// </summary>
public static class RowLock
{
    /// <summary>Null for the in-memory database of the tests, it has no transactions.</summary>
    public static async Task<IDbContextTransaction?> BeginAsync(AppDbContext db) =>
        db.Database.IsRelational() ? await db.Database.BeginTransactionAsync() : null;

    public static Task UserAsync(AppDbContext db, long id) => LockAsync(db, $"""SELECT 1 FROM "Users" WHERE "Id" = {id} FOR NO KEY UPDATE""");
    public static Task PromoCodeAsync(AppDbContext db, long id) => LockAsync(db, $"""SELECT 1 FROM "PromoCodes" WHERE "Id" = {id} FOR NO KEY UPDATE""");
    public static Task OrderAsync(AppDbContext db, long id) => LockAsync(db, $"""SELECT 1 FROM "Orders" WHERE "Id" = {id} FOR NO KEY UPDATE""");

    private static Task LockAsync(AppDbContext db, FormattableString sql) =>
        db.Database.IsRelational() ? db.Database.ExecuteSqlInterpolatedAsync(sql) : Task.CompletedTask;
}
