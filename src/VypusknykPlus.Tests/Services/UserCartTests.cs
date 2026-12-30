using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class UserCartTests
{
    private readonly string _name = Guid.NewGuid().ToString();

    private AppDbContext Db(params IInterceptor[] interceptors) => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(_name).AddInterceptors(interceptors).Options);

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    /// <summary>Before the first save runs, another request does its work, then the database refuses this one.</summary>
    private class Refusal(Func<Task> before) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (_done) return result;
            _done = true;
            await before();
            throw new DbUpdateException("duplicate key value violates unique constraint \"PK_UserCarts\"");
        }
    }

    private async Task AddBuyerAsync()
    {
        await using var db = Db();
        db.Users.Add(new User { Id = 1, FullName = "Є", Email = "a@example.com" });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Cart_IsCreatedThenChanged()
    {
        await AddBuyerAsync();
        foreach (var items in new[] { "[1]", "[1,2]" })
        {
            await using var db = Db();
            await new UserCartService(db).SaveAsync(1, Json(items));
        }
        await using var check = Db();
        Assert.Equal("[1,2]", (await new UserCartService(check).GetAsync(1)).GetRawText());
    }

    [Fact]
    public async Task FirstCart_SavedTwiceAtOnce_KeepsTheLaterOne()
    {
        await AddBuyerAsync();
        await using var db = Db(new Refusal(async () =>
        {
            await using var other = Db();
            await new UserCartService(other).SaveAsync(1, Json("[1]"));
        }));
        await new UserCartService(db).SaveAsync(1, Json("[2]"));

        await using var check = Db();
        Assert.Equal("[2]", (await check.UserCarts.SingleAsync()).ItemsJson);
    }

    [Fact]
    public async Task OtherDatabaseErrors_AreNotHidden()
    {
        await AddBuyerAsync();
        await using var db = Db(new Refusal(() => Task.CompletedTask));
        await Assert.ThrowsAsync<DbUpdateException>(() => new UserCartService(db).SaveAsync(1, Json("[2]")));
    }
}
