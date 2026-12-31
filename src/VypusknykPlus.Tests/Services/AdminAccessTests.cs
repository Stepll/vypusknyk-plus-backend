using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class AdminAccessTests : IDisposable
{
    private const long Super = 1, Manager = 2, Warehouse = 3;
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly AdminAccessService _sut;

    public AdminAccessTests()
    {
        _db.Roles.AddRange(
            new Role { Id = 1, Name = "SuperAdmin", IsSuperAdmin = true },
            new Role { Id = 2, Name = "Manager", Pages = ["orders", "admins", "warehouse", "settings.roles"] },
            new Role { Id = 3, Name = "Warehouse", Pages = ["warehouse"] });
        _db.Admins.AddRange(
            new Admin { Id = Super, Email = "s", RoleId = 1 },
            new Admin { Id = Manager, Email = "m", RoleId = 2 },
            new Admin { Id = Warehouse, Email = "w", RoleId = 3 },
            new Admin { Id = 4, Email = "d", RoleId = 1, IsDeleted = true });
        _db.SaveChanges();
        _sut = new AdminAccessService(_db, new AdminSecrets(Options.Create(new JwtSettings { Key = "k" }), new ConfigurationBuilder().Build()));
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task DeletedAdmin_HasNoAccess() => Assert.Null(await _sut.GetAsync(4));

    [Fact]
    public async Task Password_OnlyOwnOrBySuperAdmin()
    {
        await _sut.EnsureCanChangePasswordAsync(Warehouse, Warehouse);
        await _sut.EnsureCanChangePasswordAsync(Super, Warehouse);
        await _sut.EnsureCanChangePasswordAsync(0, Super);
        await Assert.ThrowsAsync<ForbiddenException>(() => _sut.EnsureCanChangePasswordAsync(Manager, Super));
    }

    [Fact]
    public async Task Role_CannotGrantMoreThanOwnRights()
    {
        await _sut.EnsureCanAssignRoleAsync(Manager, 3);
        await Assert.ThrowsAsync<ForbiddenException>(() => _sut.EnsureCanAssignRoleAsync(Manager, 1));
        await Assert.ThrowsAsync<ForbiddenException>(() => _sut.EnsureCanChangeRoleOfAdminAsync(Manager));
        await Assert.ThrowsAsync<ForbiddenException>(() => _sut.EnsureCanSaveRoleAsync(Manager, 2, ["orders", "users"]));
        await Assert.ThrowsAsync<ForbiddenException>(() => _sut.EnsureCanDeleteAdminAsync(Manager, Super));
        await _sut.EnsureCanDeleteAdminAsync(Manager, Warehouse);
    }

    [Fact]
    public void Filter_AppliesPageRules()
    {
        var warehouse = new AdminAccess(3, false, ["warehouse"]);
        var orders = new AdminPageAttribute("orders") { ReadAlso = ["warehouse"] };
        Assert.True(AdminPageFilter.IsAllowed(warehouse, orders, isRead: true, isSelf: false));
        Assert.False(AdminPageFilter.IsAllowed(warehouse, orders, isRead: false, isSelf: false));
        Assert.False(AdminPageFilter.IsAllowed(warehouse, new AdminPageAttribute("admins"), isRead: true, isSelf: true));
        Assert.True(AdminPageFilter.IsAllowed(warehouse, new AdminPageAttribute("admins") { AllowSelf = true }, isRead: false, isSelf: true));
        Assert.False(AdminPageFilter.IsAllowed(warehouse, null, isRead: true, isSelf: false));
        Assert.True(AdminPageFilter.IsAllowed(new AdminAccess(0, true, []), null, isRead: false, isSelf: false));
    }

    [Fact]
    public void EveryAdminEndpoint_DeclaresItsPage()
    {
        var missing = typeof(AdminPageFilter).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).Select(m => (t, m)))
            .Where(x => Attrs<AuthorizeAttribute>(x).Any(a => a.Roles == "Admin"))
            .Where(x => !Attrs<AdminPageAttribute>(x).Any() && !Attrs<AnyAdminAttribute>(x).Any())
            .Select(x => $"{x.t.Name}.{x.m.Name}");
        Assert.Empty(missing);
    }

    // Everything a customer or a visitor may change. A new endpoint must be added here on purpose or belong to an admin page
    private static readonly string[] OpenToCustomers =
    [
        "AuthController", "AdminAuthController", "AccountController", "OrdersController", "CartController", "PromotionsController",
        "DesignsController", "BadgeDesignsController", "CertificateDesignsController",
        "BotController", // the Telegram bot by its key, on behalf of buyers
        "ChatController", // only in the conversation of the person who asks
        "MetricsController", // only adds one to a counter from a fixed list
    ];

    [Fact]
    public void SharedData_IsChangedOnlyByAdmins()
    {
        var open = typeof(AdminPageFilter).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !OpenToCustomers.Contains(t.Name))
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).Select(m => (t, m)))
            .Where(x => x.m.GetCustomAttributes<HttpMethodAttribute>().Any(a => a.HttpMethods.Any(h => h != "GET")))
            .Where(x => Attrs<AllowAnonymousAttribute>(x).Any() || !Attrs<AuthorizeAttribute>(x).Any(a => a.Roles == "Admin"))
            .Select(x => $"{x.t.Name}.{x.m.Name}");
        Assert.Empty(open);
    }

    private static IEnumerable<T> Attrs<T>((Type t, MethodInfo m) x) where T : Attribute =>
        x.t.GetCustomAttributes<T>().Concat(x.m.GetCustomAttributes<T>());
}
