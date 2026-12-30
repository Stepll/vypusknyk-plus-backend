using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class AdminProfileTests : IDisposable
{
    private const long Super = 1, Manager = 2, Deleted = 3;
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly AdminMcpTokenService _tokens;
    private readonly AdminProfileService _sut;

    public AdminProfileTests()
    {
        _db.Roles.AddRange(new Role { Id = 1, Name = "SuperAdmin", IsSuperAdmin = true }, new Role { Id = 2, Name = "Manager", Pages = ["admins"] });
        _db.Admins.AddRange(
            new Admin { Id = Super, Email = "s@test.com", FullName = "Супер", RoleId = 1 },
            new Admin { Id = Manager, Email = "m@test.com", FullName = "Менеджер", RoleId = 2 },
            new Admin { Id = Deleted, Email = "Old@test.com", FullName = "Колишній", IsDeleted = true });
        Log(Manager, "Update", "Order", 10, 1);
        Log(Manager, "Login", "Admin", Manager, 2);
        Log(Manager, "LoginFailed", "Admin", Manager, 3);
        Log(Manager, "LoginFailed", "Admin", Manager, 60);
        Log(Super, "Update", "Admin", Manager, 4);
        Log(Super, "Update", "Order", Manager, 5);
        _db.SaveChanges();

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Admin:Email"] = "root@test.com" }).Build();
        var secrets = new AdminSecrets(Options.Create(new JwtSettings { Key = "k" }), config);
        var access = new AdminAccessService(_db, secrets);
        _tokens = new AdminMcpTokenService(_db, access, Mock.Of<IAdminAuthService>());
        _sut = new AdminProfileService(_db, access, _tokens, secrets);
    }

    public void Dispose() => _db.Dispose();

    private void Log(long admin, string action, string type, long entity, int daysAgo) => _db.AuditLogs.Add(new AuditLog
    {
        AdminId = admin, AdminName = "x", Action = action, EntityType = type, EntityId = entity, CreatedAt = DateTime.UtcNow.AddDays(-daysAgo),
    });

    [Theory]
    [InlineData("actions", 1)]
    [InlineData("logins", 3)]
    [InlineData("account", 1)]
    public async Task Logs_AreSplitByKind(string kind, int count)
    {
        var page = await _sut.GetLogsAsync(Manager, kind, 1, 20);
        Assert.Equal(count, page.Total);
        Assert.Equal(count, page.Items.Count);
    }

    [Fact]
    public Task Logs_UnknownKind_IsRefused() => Assert.ThrowsAsync<ArgumentException>(() => _sut.GetLogsAsync(Manager, "x", 1, 20));

    [Fact]
    public async Task Security_CountsRecentFailuresOnly()
    {
        _db.AdminSecurities.Add(new AdminSecurity { AdminId = Manager, IsEnabled = true, RecoveryHashes = ["a", "b"], DeviceHashes = ["d"] });
        await _db.SaveChangesAsync();
        var info = await _sut.GetSecurityAsync(Manager);
        Assert.Equal((true, 2, 1, 1), (info.TwoFactorEnabled, info.RecoveryCodesLeft, info.Devices, info.FailedLogins));
        Assert.False((await _sut.GetSecurityAsync(Super)).TwoFactorEnabled);
    }

    [Fact]
    public async Task Info_OwnNameByAnyone_EmailBySuperAdminOnly()
    {
        await _sut.ChangeInfoAsync(Manager, Manager, new("  Нове ім'я ", null));
        Assert.Equal("Нове ім'я", (await _db.Admins.FindAsync(Manager))!.FullName);
        await Assert.ThrowsAsync<ForbiddenException>(() => _sut.ChangeInfoAsync(Manager, Manager, new(null, "new@test.com")));
        await Assert.ThrowsAsync<ForbiddenException>(() => _sut.ChangeInfoAsync(Manager, Super, new("Інше", null)));
        await _sut.ChangeInfoAsync(Super, Manager, new(null, "new@test.com"));
        Assert.Equal("new@test.com", (await _db.Admins.FindAsync(Manager))!.Email);
    }

    [Theory]
    [InlineData("S@test.com")] // another admin
    [InlineData("ROOT@test.com")] // the one from the server settings
    [InlineData("not an address")]
    [InlineData("")]
    public Task Info_BadEmail_IsRefused(string email) =>
        Assert.ThrowsAsync<ArgumentException>(() => _sut.ChangeInfoAsync(Super, Manager, new(null, email)));

    [Fact]
    public async Task Token_RevokedBySuperAdmin_IsLoggedUnderTheirName()
    {
        var token = await _tokens.CreateAsync(Manager, new("Claude", "x"));
        await _tokens.RevokeAsync(Manager, token.Id, Super);
        Assert.Empty((await _sut.GetSecurityAsync(Manager)).Tokens);
        var log = await _db.AuditLogs.OrderBy(l => l.CreatedAt).LastAsync();
        Assert.Equal((Super, "Супер", Manager), (log.AdminId!.Value, log.AdminName, log.EntityId));
    }
}
