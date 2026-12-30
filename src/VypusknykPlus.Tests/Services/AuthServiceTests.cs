using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Auth;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Tests.Services;

public class AuthServiceTests : IDisposable
{
    private readonly AppDbContext _db;
    private readonly AuthService _sut;
    private readonly Mock<IGoogleAccounts> _google = new();

    public AuthServiceTests()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _db = new AppDbContext(options);

        var jwtSettings = Options.Create(new JwtSettings
        {
            Key = "super-secret-test-key-that-is-long-enough-for-hmacsha256",
            Issuer = "test-issuer",
            Audience = "test-audience",
            ExpirationInMinutes = 15,
            RefreshTokenExpirationInDays = 30
        });

        _sut = new AuthService(
            _db,
            jwtSettings,
            new Mock<IBackgroundTaskRunner>().Object,
            new Mock<IServiceScopeFactory>().Object,
            _google.Object,
            new AttemptLimiter(new MemoryCache(new MemoryCacheOptions())),
            new Mock<ILogger<AuthService>>().Object
        );
    }

    public void Dispose() => _db.Dispose();

    // ── Login ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task LoginAsync_ValidCredentials_ReturnsAuthResponseWithTokens()
    {
        var password = "Password123!";
        var user = CreateUser("login@test.com", password);
        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        var result = await _sut.LoginAsync(new LoginRequest { Email = user.Email, Password = password });

        Assert.Equal(user.Email, result.Email);
        Assert.NotEmpty(result.Token);
        Assert.NotEmpty(result.RefreshToken);
    }

    [Fact]
    public async Task LoginAsync_WrongPassword_ThrowsUnauthorizedAccessException()
    {
        var user = CreateUser("login2@test.com", "CorrectPassword123!");
        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _sut.LoginAsync(new LoginRequest { Email = user.Email, Password = "WrongPassword" }));
    }

    [Fact]
    public async Task LoginAsync_UnknownEmail_ThrowsUnauthorizedAccessException()
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _sut.LoginAsync(new LoginRequest { Email = "nobody@test.com", Password = "Password123!" }));
    }

    // ── Register ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task RegisterAsync_NewEmail_SavesUserAndReturnsAuthResponse()
    {
        var request = new RegisterRequest
        {
            Email = "new@test.com",
            Password = "Password123!",
            FullName = "Іван Франко",
            Phone = "+380501234567"
        };

        var result = await _sut.RegisterAsync(request);

        Assert.Equal(request.Email, result.Email);
        Assert.Equal(request.FullName, result.FullName);
        Assert.NotEmpty(result.Token);
        Assert.True(await _db.Users.AnyAsync(u => u.Email == request.Email));
    }

    [Fact]
    public async Task RegisterAsync_DuplicateEmail_ThrowsArgumentException()
    {
        var user = CreateUser("dup@test.com", "Password123!");
        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _sut.RegisterAsync(new RegisterRequest
            {
                Email = user.Email,
                Password = "Password123!",
                FullName = "Duplicate"
            }));
    }

    // ── Refresh token ─────────────────────────────────────────────────────────

    [Fact]
    public async Task RefreshTokenAsync_ValidToken_RevokesOldAndReturnsNewTokens()
    {
        var user = CreateUser("refresh@test.com", "Password123!");
        _db.Users.Add(user);

        var oldToken = new RefreshToken
        {
            Token = TokenHash.Of("valid-refresh-token"),
            ExpiresAt = DateTime.UtcNow.AddDays(30),
            CreatedAt = DateTime.UtcNow,
            UserId = user.Id,
            User = user
        };
        _db.RefreshTokens.Add(oldToken);
        await _db.SaveChangesAsync();

        var result = await _sut.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "valid-refresh-token" });

        Assert.NotEmpty(result.Token);
        Assert.NotEqual("valid-refresh-token", result.RefreshToken);
        Assert.True((await _db.RefreshTokens.FindAsync(oldToken.Id))!.IsRevoked);
    }

    [Fact]
    public async Task RefreshTokenAsync_RevokedToken_ThrowsUnauthorizedAccessException()
    {
        var user = CreateUser("revoked@test.com", "Password123!");
        _db.Users.Add(user);
        _db.RefreshTokens.Add(new RefreshToken
        {
            Token = TokenHash.Of("revoked-token"),
            ExpiresAt = DateTime.UtcNow.AddDays(30),
            CreatedAt = DateTime.UtcNow,
            IsRevoked = true,
            UserId = user.Id,
            User = user
        });
        await _db.SaveChangesAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _sut.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = "revoked-token" }));
    }

    private async Task<(User User, string First)> SignInAsync()
    {
        var user = CreateUser("family@test.com", "Password123!");
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        return (user, (await _sut.LoginAsync(new LoginRequest { Email = user.Email!, Password = "Password123!" })).RefreshToken);
    }

    private Task<AuthResponse> RefreshAsync(string token) => _sut.RefreshTokenAsync(new RefreshTokenRequest { RefreshToken = token });

    [Fact]
    public async Task Refresh_SameTokenFromTwoTabs_BothGetASession()
    {
        var (_, first) = await SignInAsync();

        var tabOne = await RefreshAsync(first);
        var tabTwo = await RefreshAsync(first);

        await RefreshAsync(tabOne.RefreshToken);
        await RefreshAsync(tabTwo.RefreshToken);
        Assert.False(await _db.RefreshTokens.AnyAsync(t => t.Token == first));
    }

    [Fact]
    public async Task Refresh_OldTokenComesBack_EndsOnlyThatSession()
    {
        var (_, first) = await SignInAsync();
        var other = (await _sut.LoginAsync(new LoginRequest { Email = "family@test.com", Password = "Password123!" })).RefreshToken;
        var next = await RefreshAsync(first);
        (await _db.RefreshTokens.SingleAsync(t => t.Token == TokenHash.Of(first))).RotatedAt = DateTime.UtcNow.AddMinutes(-2);
        await _db.SaveChangesAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RefreshAsync(first));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RefreshAsync(next.RefreshToken));
        await RefreshAsync(other);
    }

    [Fact]
    public async Task Refresh_JustUsedTokenAfterPasswordChange_GivesNothing()
    {
        var (user, first) = await SignInAsync();
        await RefreshAsync(first);
        await _sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest { CurrentPassword = "Password123!", NewPassword = "NewPassword123!" });

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RefreshAsync(first));
    }

    // ── ChangePassword ────────────────────────────────────────────────────────

    [Fact]
    public async Task ChangePasswordAsync_ValidCurrentPassword_RevokesAllRefreshTokens()
    {
        const string currentPassword = "OldPassword123!";
        var user = CreateUser("changepass@test.com", currentPassword);
        _db.Users.Add(user);

        _db.RefreshTokens.AddRange(Enumerable.Range(0, 3).Select(_ => new RefreshToken
        {
            Token = Guid.NewGuid().ToString(),
            ExpiresAt = DateTime.UtcNow.AddDays(30),
            CreatedAt = DateTime.UtcNow,
            UserId = user.Id
        }));
        await _db.SaveChangesAsync();

        var session = await _sut.ChangePasswordAsync(user.Id, new ChangePasswordRequest
        {
            CurrentPassword = currentPassword,
            NewPassword = "NewPassword123!"
        });

        // Only the device where the password was changed stays signed in
        Assert.Equal(1, await _db.RefreshTokens.CountAsync(rt => rt.UserId == user.Id && !rt.IsRevoked));
        Assert.NotEmpty((await RefreshAsync(session.RefreshToken)).Token);
        Assert.True(session.HasPassword);
    }

    [Fact]
    public async Task ChangePasswordAsync_NeedsTheCurrentPassword()
    {
        var user = CreateUser("wrongpass@test.com", "OldPassword123!");
        var google = new User { Email = "google@test.com", FullName = "Олена", GoogleId = "g2" };
        _db.Users.AddRange(user, google);
        await _db.SaveChangesAsync();
        Task Change(User u) => _sut.ChangePasswordAsync(u.Id, new ChangePasswordRequest { CurrentPassword = "x", NewPassword = "NewPassword123!" });

        await Assert.ThrowsAsync<ArgumentException>(() => Change(user));
        await Assert.ThrowsAsync<ArgumentException>(() => Change(google));
        Assert.Null(google.PasswordHash);
    }

    // ── Protection ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Login_StopsGuessing_EvenWithTheRightPassword()
    {
        _db.Users.Add(CreateUser("guess@test.com", "Right123!"));
        await _db.SaveChangesAsync();
        Task Try(string password, string email = "guess@test.com") => _sut.LoginAsync(new LoginRequest { Email = email, Password = password });

        // A success starts the count again
        for (var i = 0; i < 14; i++) await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Try("wrong"));
        await Try("Right123!");
        for (var i = 0; i < 15; i++) await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Try("wrong", i % 2 == 0 ? "guess@test.com" : "nobody@test.com"));
        for (var i = 0; i < 7; i++) await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Try("wrong"));
        await Assert.ThrowsAsync<TooManyRequestsException>(() => Try("Right123!", " GUESS@test.com"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Try("wrong", "other@test.com"));
    }

    [Fact]
    public async Task ForgotPassword_SendsAtMostThreeLettersInARow()
    {
        _db.Users.Add(CreateUser("mail@test.com", "Right123!"));
        await _db.SaveChangesAsync();
        for (var i = 0; i < 6; i++) await _sut.ForgotPasswordAsync(new ForgotPasswordRequest { Email = "mail@test.com" });
        Assert.Equal(3, await _db.PasswordResetTokens.CountAsync());
        Assert.Equal(1, await _db.PasswordResetTokens.CountAsync(t => !t.IsUsed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Google_DropsPasswordAndSessions_OfAnUnconfirmedAccount(bool confirmed)
    {
        var user = CreateUser("Victim@test.com", "Attacker1");
        user.IsEmailVerified = confirmed;
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        var before = await _sut.LoginAsync(new LoginRequest { Email = "Victim@test.com", Password = "Attacker1" });
        _google.Setup(g => g.GetAsync("t")).ReturnsAsync(new GoogleAccount("g1", "victim@test.com", "Власник"));

        var result = await _sut.GoogleLoginAsync(new GoogleLoginRequest { AccessToken = "t" });

        Assert.Equal((user.Id, true, "g1"), (result.Id, user.IsEmailVerified, user.GoogleId));
        Assert.Equal(confirmed, user.PasswordHash is not null);
        Assert.Equal(!confirmed, (await _db.RefreshTokens.SingleAsync(t => t.Token == TokenHash.Of(before.RefreshToken))).IsRevoked);
        Assert.False((await _db.RefreshTokens.SingleAsync(t => t.Token == TokenHash.Of(result.RefreshToken))).IsRevoked);

        // The next sign-in keeps a password the owner may have set by then
        user.PasswordHash = "set later";
        await _sut.GoogleLoginAsync(new GoogleLoginRequest { AccessToken = "t" });
        Assert.Equal("set later", user.PasswordHash);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static User CreateUser(string email, string password, long id = 0) => new()
    {
        Id = id,
        Email = email,
        FullName = "Тестовий Користувач",
        PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow
    };
}
