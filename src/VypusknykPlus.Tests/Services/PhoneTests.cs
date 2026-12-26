using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.DTOs.Auth;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class PhoneTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly AdminService _admin;
    private readonly AuthService _auth;

    public PhoneTests()
    {
        _admin = new AdminService(_db, Mock.Of<IImageService>(), Mock.Of<IEmailService>(), Mock.Of<IBackgroundTaskRunner>());
        _auth = new AuthService(_db,
            Options.Create(new JwtSettings { Key = "super-secret-test-key-that-is-long-enough-for-hmacsha256", Issuer = "i", Audience = "a", ExpirationInMinutes = 15, RefreshTokenExpirationInDays = 30 }),
            Mock.Of<IBackgroundTaskRunner>(), Mock.Of<IServiceScopeFactory>(),
            Mock.Of<IGoogleAccounts>(), new AttemptLimiter(new MemoryCache(new MemoryCacheOptions())), Mock.Of<ILogger<AuthService>>());
    }

    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData("+380671234567")]
    [InlineData("+380 67 123 45 67")]
    [InlineData("380671234567")]
    [InlineData("067 123-45-67")]
    [InlineData("8 (067) 123 45 67")]
    [InlineData(" +380 67 1234567 ")]
    public void Any_usual_spelling_is_stored_the_same_way(string typed)
    {
        Assert.True(PhoneNumber.IsValid(typed));
        Assert.Equal("+380671234567", PhoneNumber.Normalize(typed));
    }

    [Theory]
    [InlineData("+38067123456")]
    [InlineData("+3806712345678")]
    [InlineData("+48123456789")]
    [InlineData("телефон")]
    public void Wrong_numbers_are_refused(string typed)
    {
        Assert.False(PhoneNumber.IsValid(typed));
        Assert.Throws<ArgumentException>(() => PhoneNumber.Normalize(typed));
    }

    [Fact]
    public async Task Admin_changes_and_clears_the_phone()
    {
        var user = await AddUserAsync("+380671111111");

        var changed = await _admin.PatchUserInfoAsync(user.Id, new PatchUserInfoRequest { Phone = "067 222 22 22" });
        Assert.Equal("+380672222222", changed!.Phone);

        // Saving the same number again is not a conflict with oneself
        await _admin.PatchUserInfoAsync(user.Id, new PatchUserInfoRequest { Phone = "+380 67 222 22 22" });

        var cleared = await _admin.PatchUserInfoAsync(user.Id, new PatchUserInfoRequest { Phone = "" });
        Assert.Null(cleared!.Phone);
    }

    [Fact]
    public async Task Admin_is_told_who_has_the_number()
    {
        var guest = await AddUserAsync("+380673333333", isGuest: true);
        var user = await AddUserAsync("+380671111111");

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            _admin.PatchUserInfoAsync(user.Id, new PatchUserInfoRequest { Phone = "0673333333" }));

        Assert.Contains($"ID {guest.Id}", ex.Message);
        Assert.Contains("гість", ex.Message);
    }

    [Fact]
    public async Task Profile_stores_a_clean_phone_and_refuses_a_taken_one()
    {
        await AddUserAsync("+380673333333");
        var user = await AddUserAsync(null);

        var saved = await _auth.UpdateProfileAsync(user.Id, new UpdateProfileRequest { FullName = "Тест", Phone = "+380 67 123 45 67" });
        Assert.Equal("+380671234567", saved.Phone);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _auth.UpdateProfileAsync(user.Id, new UpdateProfileRequest { FullName = "Тест", Phone = "+380673333333" }));

        // An empty phone must be stored as "no phone": two empty strings would break the unique index
        var cleared = await _auth.UpdateProfileAsync(user.Id, new UpdateProfileRequest { FullName = "Тест", Phone = "" });
        Assert.Null(cleared.Phone);
        Assert.Null((await _db.Users.FindAsync(user.Id))!.Phone);
    }

    [Fact]
    public async Task Registration_takes_the_phone_but_not_the_guest()
    {
        var guest = await AddUserAsync("+380673333333", isGuest: true);
        _db.Orders.Add(new Order { OrderNumber = "1", UserId = guest.Id });
        await _db.SaveChangesAsync();

        var created = await _auth.RegisterAsync(new RegisterRequest { Email = "new@test.com", Password = "Password1", FullName = "Тест", Phone = "+380 67 333 33 33" });

        Assert.NotEqual(guest.Id, created.Id);
        Assert.Equal("+380673333333", created.Phone);
        Assert.True(guest.IsGuest);
        Assert.Null(guest.Phone);
        Assert.Equal(guest.Id, (await _db.Orders.SingleAsync()).UserId);
    }

    [Fact]
    public async Task Profile_takes_the_phone_of_a_guest_but_not_of_an_account()
    {
        var guest = await AddUserAsync("+380673333333", isGuest: true);
        await AddUserAsync("+380674444444");
        var user = await AddUserAsync(null);

        await _auth.UpdateProfileAsync(user.Id, new UpdateProfileRequest { FullName = "Тест", Phone = "0673333333" });
        Assert.Equal(("+380673333333", null), (user.Phone, guest.Phone));
        await Assert.ThrowsAsync<ArgumentException>(() => _auth.UpdateProfileAsync(user.Id, new UpdateProfileRequest { FullName = "Тест", Phone = "0674444444" }));
    }

    private async Task<User> AddUserAsync(string? phone, bool isGuest = false)
    {
        var user = new User { FullName = "Тест", Phone = phone, IsGuest = isGuest, Email = isGuest ? null : Guid.NewGuid() + "@test.com" };
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        return user;
    }
}
