using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Moq;
using VypusknykPlus.Api.Mcp;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Assistant;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class AdminMcpTests : IDisposable
{
    private const long Manager = 2, Warehouse = 3;
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IAdminAuthService> _auth = new();
    private readonly AdminMcpTokenService _tokens;
    private readonly AdminAssistant _sut;

    public AdminMcpTests()
    {
        _db.Roles.AddRange(new Role { Id = 2, Name = "Manager", Pages = ["orders"] }, new Role { Id = 3, Name = "Warehouse", Pages = ["warehouse"] });
        _db.Admins.AddRange(
            new Admin { Id = Manager, Email = "m", FullName = "Олена", RoleId = 2, PasswordHash = "one" },
            new Admin { Id = Warehouse, Email = "w", FullName = "Іван", RoleId = 3, PasswordHash = "two" });
        _db.OrderStatuses.AddRange(
            new OrderStatus { Id = 1, Name = "Прийнято", SortOrder = 1 }, new OrderStatus { Id = 2, Name = "Виробництво", SortOrder = 2 },
            new OrderStatus { Id = 4, Name = "Доставлено", SortOrder = 4, IsFinal = true }, new OrderStatus { Id = 9, Name = "Чернетка від агента", SortOrder = 9, IsDraft = true });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "НП", Slug = "nova-poshta" });
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "50%", Slug = "prepay-50" });
        // 22:30 UTC is already the next day in Kyiv
        Order(1, "VIP-AAAAAA", 1, new DateTime(2026, 12, 1, 22, 30, 0, DateTimeKind.Utc));
        Order(2, "VIP-BBBBBB", 1, new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc), paid: 500);
        Order(3, "VIP-CCCCCC", 9, new DateTime(2026, 12, 2, 11, 0, 0, DateTimeKind.Utc));
        _db.SaveChanges();

        var access = new AdminAccessService(_db, new AdminSecrets(Options.Create(new JwtSettings { Key = "k" }), new ConfigurationBuilder().Build()));
        _tokens = new AdminMcpTokenService(_db, access, _auth.Object);
        _sut = new AdminAssistant(_db, new AdminService(_db, Mock.Of<IImageService>(), Mock.Of<IEmailService>(), Mock.Of<IBackgroundTaskRunner>()),
            new WarehouseService(_db), Mock.Of<IAppSettingsService>(s => s.GetPublicAsync() == Task.FromResult(new Dictionary<string, string>())),
            Mock.Of<ICurrentAdminProvider>(), Options.Create(new EmailSettings { AdminPanelUrl = "https://admin.example/" }));
    }

    public void Dispose() => _db.Dispose();

    private void Order(long id, string number, long status, DateTime created, decimal paid = 0) => _db.Orders.Add(new Order
    {
        Id = id, OrderNumber = number, StatusId = status, CreatedAt = created, Total = 1000, DeliveryMethodId = 1, PaymentMethodId = 1,
        Recipient = new() { FullName = "Коваль Марія", Phone = "+380501112233" }, Delivery = new() { City = "Київ" },
        Payments = paid > 0 ? [new() { Amount = paid }] : [],
        Items = [new() { Name = "Стрічка", Quantity = 3, Price = 100, NamesData = new() { School = "Ліцей", Groups = [new() { ClassName = "11-А", Names = "Кoваль Олена\nБондар Іван" }] } }],
    });

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static async Task<JsonElement> Read(Task<object> answer) => JsonSerializer.SerializeToElement(await answer, Json);
    private Task<AdminMcpTokenCreated> Create(long admin = Manager) => _tokens.CreateAsync(admin, new(" Claude ", "p"));

    [Fact]
    public async Task Token_OpensRightsOfItsOwner_AndIsNotKept()
    {
        var created = await Create();
        var row = await _db.AdminMcpTokens.SingleAsync();
        Assert.DoesNotContain(created.Token, JsonSerializer.Serialize(row));
        Assert.DoesNotContain(created.Token, (await _db.AuditLogs.SingleAsync()).ChangesJson);
        var found = await _tokens.FindAsync(created.Token);
        Assert.Equal((Manager, "Олена"), (found!.Value.Access.AdminId, found.Value.AdminName));
        Assert.NotNull(row.LastUsedAt);
        foreach (var wrong in new[] { null, "", "vp_", created.Token + "0", created.Token[3..], row.TokenHash }) Assert.Null(await _tokens.FindAsync(wrong));
    }

    [Fact]
    public async Task Token_NeedsThePassword()
    {
        _auth.Setup(a => a.CheckPasswordAsync(Manager, "p")).ThrowsAsync(new ArgumentException("no"));
        await Assert.ThrowsAsync<ArgumentException>(() => Create());
        Assert.Empty(_db.AdminMcpTokens);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("role")]
    [InlineData("deleted")]
    [InlineData("unused")]
    [InlineData("revoked")]
    public async Task Token_Ends(string reason)
    {
        var created = await Create();
        var admin = await _db.Admins.SingleAsync(a => a.Id == Manager);
        if (reason == "password") admin.PasswordHash = "new";
        if (reason == "role") admin.RoleId = 3;
        if (reason == "deleted") admin.IsDeleted = true;
        if (reason == "unused") (await _db.AdminMcpTokens.SingleAsync()).CreatedAt = DateTime.UtcNow.AddDays(-91);
        await _db.SaveChangesAsync();
        if (reason == "revoked") await _tokens.RevokeAsync(Manager, created.Id);
        else Assert.False(Assert.Single(await _tokens.ListAsync(Manager)).IsActive);
        Assert.Null(await _tokens.FindAsync(created.Token));
    }

    [Fact]
    public async Task Tokens_AreOnlyOwn_AndLimited()
    {
        var created = await Create();
        Assert.Empty(await _tokens.ListAsync(Warehouse));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _tokens.RevokeAsync(Warehouse, created.Id));
        for (var i = 1; i < 10; i++) await Create();
        await Assert.ThrowsAsync<ArgumentException>(() => Create());
    }

    [Fact]
    public void Tools_FollowThePagesOfTheRole()
    {
        static string Tools(params string[] pages) => string.Join(" ", McpSetup.AdminToolsFor(new(5, false, pages)).Select(t => t.ProtocolTool.Name).Order());
        Assert.Equal("change_order_status names_for_print order_details orders", Tools("orders"));
        Assert.Equal("names_for_print order_details orders stock", Tools("warehouse"));
        Assert.Equal("stock", Tools("deliveries"));
        Assert.Equal("preview_products product_fields products save_products", Tools("products"));
        Assert.Equal("", Tools("users", "settings.app"));
        Assert.Equal(9, McpSetup.AdminToolsFor(new(0, true, [])).Count());
        Assert.Empty(McpSetup.AdminToolsFor(null));
    }

    [Fact]
    public async Task Orders_CountKyivDays_WithoutDrafts()
    {
        var day = new DateOnly(2026, 12, 2);
        var all = await Read(_sut.OrdersAsync(day, day, null, false, null, 1));
        Assert.Equal((2, 2000m, 500m), (all.GetProperty("found").GetInt32(), all.GetProperty("total_uah").GetDecimal(), all.GetProperty("paid_uah").GetDecimal()));
        Assert.Equal(1, all.GetProperty("orders").GetArrayLength());
        var first = new DateOnly(2026, 12, 1);
        Assert.Equal(0, (await Read(_sut.OrdersAsync(first, first, null, false, null, 9))).GetProperty("found").GetInt32());
        var waiting = await Read(_sut.OrdersAsync(null, null, "прийнято", true, "050 111-22-33", 9));
        Assert.Equal("VIP-AAAAAA", waiting.GetProperty("orders")[0].GetProperty("number").GetString());
        Assert.Equal(1, waiting.GetProperty("found").GetInt32());
        Assert.Contains("Виробництво", (await Assert.ThrowsAsync<ArgumentException>(() => _sut.OrdersAsync(null, null, "готово", false, null, 9))).Message);
    }

    [Fact]
    public async Task Names_AreGivenAsWritten_WithWarnings()
    {
        var item = (await Read(_sut.NamesAsync(["vip-aaaaaa"]))).GetProperty("orders")[0].GetProperty("items")[0];
        Assert.Equal("Кoваль Олена", item.GetProperty("classes")[0].GetProperty("names")[0].GetString());
        Assert.Equal(1, item.GetProperty("without_name").GetInt32());
        Assert.Contains("Латинські", item.GetProperty("check_before_print").ToString());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.NamesAsync(["VIP-ZZZZZZ"]));
    }

    [Fact]
    public async Task Status_ChangesOnlyAfterConfirmation()
    {
        long Status(long id) => _db.Orders.AsNoTracking().Single(o => o.Id == id).StatusId;
        var preview = await Read(_sut.ChangeStatusAsync("VIP-AAAAAA", "виробництво", false));
        Assert.False(preview.GetProperty("done").GetBoolean());
        Assert.Contains("500", preview.GetProperty("warnings").ToString());
        Assert.Equal(1, Status(1));
        Assert.True((await Read(_sut.ChangeStatusAsync("VIP-AAAAAA", "виробництво", true))).GetProperty("done").GetBoolean());
        Assert.Equal(2, Status(1));
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.ChangeStatusAsync("VIP-CCCCCC", "Виробництво", true));
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.ChangeStatusAsync("VIP-BBBBBB", "Чернетка від агента", true));
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.ChangeStatusAsync("VIP-BBBBBB", "Прийнято", true));
    }
}
