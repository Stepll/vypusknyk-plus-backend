using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class AdminTwoFactorTests : IDisposable
{
    private const string Password = "long-password-1", RootPassword = "root-password-1";
    private static readonly AdminClient Client = new("1.2.3.4", "Safari");
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IBackgroundTaskRunner> _background = new();
    private readonly AdminSecrets _secrets;
    private readonly AdminAuthService _sut;
    private readonly AdminAccessService _access;

    public AdminTwoFactorTests()
    {
        var jwt = Options.Create(new JwtSettings { Key = "test-key-test-key-test-key-test-key", Issuer = "i", Audience = "a" });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Admin:Email"] = "root@test.com", ["Admin:Password"] = RootPassword,
        }).Build();
        _secrets = new AdminSecrets(jwt, config);
        _sut = new AdminAuthService(_db, jwt, new AttemptLimiter(new MemoryCache(new MemoryCacheOptions())), _secrets, _background.Object);
        _access = new AdminAccessService(_db, _secrets);
        _db.Admins.Add(new Admin { Id = 7, Email = "a@test.com", FullName = "Адмін", PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password, 4) });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private Task<AdminAuthResponse> LoginAsync(string? code = null, string? device = "d1", string email = "a@test.com", string password = Password) =>
        _sut.LoginAsync(new AdminLoginRequest { Email = email, Password = password, Code = code, Device = device }, Client);

    private async Task<string> CodeAsync(long id, int shift = 0)
    {
        var secret = _secrets.Decrypt((await _db.AdminSecurities.SingleAsync(s => s.AdminId == id)).Secret!, id)!;
        return Totp.Code(secret, Totp.StepAt(DateTime.UtcNow) + shift);
    }

    private async Task<IReadOnlyList<string>> EnableAsync(long id, string password)
    {
        await _sut.SetupTwoFactorAsync(id, password);
        return (await _sut.EnableTwoFactorAsync(id, await CodeAsync(id, -1))).Codes;
    }

    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(20000000000, "353130")]
    public void Codes_MatchTheStandard(long seconds, string expected) =>
        Assert.Equal(expected, Totp.Code(Encoding.ASCII.GetBytes("12345678901234567890"), seconds / 30));

    [Fact]
    public void Base32_MatchesTheStandard() => Assert.Equal("MZXW6YTBOI", Totp.Base32(Encoding.ASCII.GetBytes("foobar")));

    [Theory]
    [InlineData(7, "a@test.com", Password)]
    [InlineData(0, "root@test.com", RootPassword)]
    public async Task Login_AsksForTheCode_AndTakesItOnce(long id, string email, string password)
    {
        Assert.NotEmpty((await LoginAsync(email: email, password: password)).Token);
        await EnableAsync(id, password);

        var asked = await LoginAsync(email: email, password: password);
        Assert.True(asked.TwoFactorRequired);
        Assert.Empty(asked.Token);

        var code = await CodeAsync(id);
        Assert.NotEmpty((await LoginAsync(code, email: email, password: password)).Token);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => LoginAsync(code, email: email, password: password));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => LoginAsync("abc", email: email, password: password));
    }

    [Fact]
    public async Task RecoveryCode_WorksOnce_AndIsNotStoredAsText()
    {
        var codes = await EnableAsync(7, Password);
        Assert.Equal(10, codes.Distinct().Count());

        Assert.NotEmpty((await LoginAsync(codes[0].ToLowerInvariant())).Token);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => LoginAsync(codes[0]));
        Assert.Equal(9, (await _sut.GetTwoFactorAsync(7)).RecoveryCodesLeft);
        Assert.DoesNotContain((await _db.AdminSecurities.SingleAsync()).RecoveryHashes, codes.Contains);
    }

    [Fact]
    public async Task Disable_NeedsPasswordAndCode_ResetNeedsAnotherAdmin()
    {
        await EnableAsync(7, Password);
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.DisableTwoFactorAsync(7, "wrong", "000000"));
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.DisableTwoFactorAsync(7, Password, "abc"));
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.ResetTwoFactorAsync(7, 7));
        await Assert.ThrowsAsync<ForbiddenException>(() => _sut.ResetTwoFactorAsync(7, 0));
        Assert.True((await _sut.GetTwoFactorAsync(7)).IsEnabled);

        await _sut.ResetTwoFactorAsync(0, 7);
        Assert.NotEmpty((await LoginAsync()).Token);
    }

    [Fact]
    public async Task ChangedPasswordOrRole_EndsTheSession()
    {
        async Task<bool> WorksAsync(string token) => (await _access.GetAsync(7))!.IsCurrent(
            new ClaimsPrincipal(new ClaimsIdentity(new JwtSecurityTokenHandler().ReadJwtToken(token).Claims)));

        var token = (await LoginAsync()).Token;
        Assert.True(await WorksAsync(token));
        var admin = await _db.Admins.SingleAsync();
        admin.RoleId = 3;
        await _db.SaveChangesAsync();
        Assert.False(await WorksAsync(token));

        token = (await LoginAsync()).Token;
        admin.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password, 4);
        await _db.SaveChangesAsync();
        Assert.False(await WorksAsync(token));
    }

    [Fact]
    public async Task SignIns_AreInTheHistory_AndNewDeviceGetsALetter()
    {
        await LoginAsync();
        await LoginAsync();
        await LoginAsync(device: "d2");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => LoginAsync(password: "wrong"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => LoginAsync(email: "nobody@test.com"));

        Assert.Equal(["Login", "Login", "Login", "LoginFailed"], await _db.AuditLogs.OrderBy(l => l.Id).Select(l => l.Action).ToListAsync());
        _background.Verify(b => b.Run("new admin device email", It.IsAny<Func<IServiceProvider, Task>>()), Times.Exactly(2));
    }
}
