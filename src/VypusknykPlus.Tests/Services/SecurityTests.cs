using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.DTOs.Promotions;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class SecurityTests : IDisposable
{
    private static readonly IImageService Images = Mock.Of<IImageService>(i => i.StorageUrl == "https://shop.example/storage/");
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IPromotionService> _promotions = new();
    private readonly OrderService _orders;

    public SecurityTests()
    {
        _promotions.Setup(p => p.CalculateDiscountAsync(It.IsAny<decimal>(), It.IsAny<long?>(), It.IsAny<long?>(), It.IsAny<List<CartItemForDiscount>>()))
            .ReturnsAsync((decimal total, long? _, long? _, List<CartItemForDiscount> _) => new CalculateDiscountResponse { FinalTotal = total });
        var settings = new Mock<IAppSettingsService>();
        settings.Setup(s => s.GetPublicAsync()).ReturnsAsync([]);
        _orders = new OrderService(_db, new OrderPricingService(_db), Mock.Of<ILogger<OrderService>>(), Mock.Of<IBackgroundTaskRunner>(), _promotions.Object, settings.Object, Images);
    }

    public void Dispose() => _db.Dispose();

    // ── Guest orders ──

    [Fact]
    public async Task Orders_AreClaimed_OnlyByDeviceTokenOrConfirmedEmail()
    {
        _db.Users.AddRange(
            new User { Id = 1, IsGuest = true, FullName = "Гість" },
            new User { Id = 2, FullName = "Інший", Email = "other@example.com" },
            new User { Id = 5, FullName = "Новий", Email = "Buyer@example.com" });
        _db.Orders.AddRange(
            new Order { Id = 1, OrderNumber = "nobody's" },
            new Order { Id = 2, OrderNumber = "email", Email = "buyer@Example.com" },
            new Order { Id = 3, OrderNumber = "guest email", Email = "buyer@example.com", UserId = 1, GuestToken = "a" },
            new Order { Id = 4, OrderNumber = "guest token", UserId = 1, GuestToken = "b" },
            new Order { Id = 5, OrderNumber = "other account", Email = "buyer@example.com", UserId = 2, GuestToken = "b" });
        await _db.SaveChangesAsync();
        async Task<string> Mine() => string.Join(",", await _db.Orders.Where(o => o.UserId == 5).Select(o => o.Id).OrderBy(i => i).ToListAsync());

        foreach (var token in new[] { null, "", " ", "unknown" }) await _orders.ClaimGuestOrdersAsync(5, token);
        Assert.Equal("", await Mine());
        await _orders.ClaimGuestOrdersAsync(5, "b");
        Assert.Equal("4", await Mine());

        (await _db.Users.FindAsync(5L))!.IsEmailVerified = true;
        await _db.SaveChangesAsync();
        await _orders.ClaimGuestOrdersAsync(5, null);
        Assert.Equal("2,3,4", await Mine());

        Assert.Empty((await _orders.GetGuestOrdersAsync("")).Items);
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(85.0, null, true)]
    [InlineData(70.0, null, false)]
    [InlineData(null, "https://evil.example/1.png", false)]
    public async Task Order_IsRefused_WhenSumChangedOrPhotoIsForeign(double? seen, string? photo, bool ok)
    {
        _db.Products.Add(new Product { Id = 1, Name = "Медаль", Price = 85, Category = new ProductCategory { Id = 1, Name = "Медалі" } });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "НП", Slug = "nova-poshta", IsEnabled = true });
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "50%", Slug = "prepay-50", IsEnabled = true });
        _db.OrderStatuses.Add(new OrderStatus { Id = 1, Name = "Прийнято" });
        await _db.SaveChangesAsync();
        var create = () => _orders.CreateAsync(null, new CreateOrderRequest
        {
            Items = [new() { ProductId = 1, Name = "Медаль", Qty = 1, Price = 85, BadgeCustomization = photo is null ? null : new() { PhotoUrl = photo } }],
            Delivery = new() { Method = "nova-poshta", City = "Київ", Warehouse = "№1" },
            Recipient = new() { FullName = "Гість", Phone = "+380501112233" }, Payment = "prepay-50", ExpectedTotal = (decimal?)seen,
        });
        if (ok) Assert.Equal(85, (await create()).Total); else await Assert.ThrowsAsync<ArgumentException>(create);
        Assert.Equal(ok ? 1 : 0, await _db.Orders.CountAsync());
    }

    [Theory]
    [InlineData(false, false, 1L)]
    [InlineData(true, false, null)]
    [InlineData(true, true, null)]
    public async Task GuestOrder_DoesNotTouchTheAccountWithThatPhone(bool registered, bool deleted, long? owner)
    {
        _db.Users.Add(new User { Id = 1, FullName = "Є", Phone = "+380501112233", IsGuest = !registered, IsDeleted = deleted });
        _db.Products.Add(new Product { Id = 1, Name = "Медаль", Price = 85, Category = new ProductCategory { Id = 1, Name = "Медалі" } });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "НП", Slug = "nova-poshta", IsEnabled = true });
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "Накладний", Slug = "cod", IsEnabled = true });
        _db.OrderStatuses.Add(new OrderStatus { Id = 1, Name = "Прийнято" });
        await _db.SaveChangesAsync();

        await _orders.CreateAsync(null, new CreateOrderRequest
        {
            Items = [new() { ProductId = 1, Name = "Медаль", Qty = 1, Price = 85 }],
            Delivery = new() { Method = "nova-poshta", City = "Київ", Warehouse = "№1", CityRef = Guid.NewGuid(), WarehouseRef = Guid.NewGuid() },
            Recipient = new() { FullName = "Хтось", Phone = "0501112233" },
            Payment = "cod",
            GuestToken = "device",
            UserPromoCardId = 9,
        });

        Assert.Equal((owner, "device"), await _db.Orders.Select(o => new ValueTuple<long?, string?>(o.UserId, o.GuestToken)).SingleAsync());
        _promotions.Verify(p => p.CalculateDiscountAsync(85, 9, null, It.IsAny<List<CartItemForDiscount>>()), Times.Once);
        Assert.Single((await _orders.GetGuestOrdersAsync("device")).Items);
    }

    // ── Google ──

    private class FakeGoogle(string audience, string tokenOwner, bool verified, HttpStatusCode code = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(new HttpResponseMessage(code)
        {
            Content = new StringContent(request.RequestUri!.Host == "oauth2.googleapis.com"
                ? $$"""{"aud":"{{audience}}","sub":"{{tokenOwner}}","email_verified":"true","expires_in":"3000"}"""
                : $$"""{"sub":"1","email":"a@example.com","name":"А","email_verified":{{(verified ? "true" : "false")}}}""", Encoding.UTF8, "application/json"),
        });
    }

    private static Task<GoogleAccount> Google(HttpMessageHandler handler, string? clientId = "shop") => new GoogleAccounts(new HttpClient(handler),
        new ConfigurationBuilder().AddInMemoryCollection([new("Google:ClientId", clientId)]).Build(), Mock.Of<ILogger<GoogleAccounts>>()).GetAsync("token");

    [Fact]
    public async Task Google_AcceptsOnlyTokensIssuedForTheShop()
    {
        Assert.Equal(new GoogleAccount("1", "a@example.com", "А"), await Google(new FakeGoogle("shop", "1", true)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Google(new FakeGoogle("another site", "1", true)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Google(new FakeGoogle("shop", "2", true)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Google(new FakeGoogle("shop", "1", false)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Google(new FakeGoogle("shop", "1", true, HttpStatusCode.BadRequest)));
        await Assert.ThrowsAsync<ArgumentException>(() => Google(new FakeGoogle("", "1", true), ""));
    }

    // ── Limits ──

    [Theory]
    [InlineData("::ffff:172.18.0.1", null)]
    [InlineData("127.0.0.1", null)]
    [InlineData("10.0.0.5", null)]
    [InlineData("::ffff:93.184.216.34", "93.184.216.34")]
    [InlineData("93.184.216.34", "93.184.216.34")]
    [InlineData("2001:db8:1:2:3:4:5:6", "20010DB800010002")]
    public void Limit_IsPerBuyerAddress(string ip, string? key) => Assert.Equal(key, RateLimits.ClientKey(IPAddress.Parse(ip)));

    // ── Letters ──

    private const string Html = "<a href=\"https://evil.example\">приз</a>";

    [Fact]
    public async Task Letters_ShowCustomerDataAsText()
    {
        foreach (var body in new[] { EmailService.ActivationBody(Html, "https://shop/v"), EmailService.ResetBody(Html, "https://shop/r"), EmailService.Greeting(Html) })
        {
            Assert.DoesNotContain("<a href=\"https://evil", body);
            Assert.Contains("&lt;a href=", body);
        }
        Assert.Contains("href=\"https://shop/r\"", EmailService.ResetBody("А", "https://shop/r"));
        Assert.Equal("Вітаємо!", EmailService.Greeting(""));

        var sent = new List<string>();
        var email = new Mock<IEmailService>();
        email.Setup(e => e.SendRawEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Callback((string _, string _, string b) => sent.Add(b));

        _db.Users.Add(new User { Id = 1, FullName = Html, Email = "a@example.com" });
        _db.NotificationTriggerConfigs.AddRange(
            new NotificationTriggerConfig { TriggerType = "new_order", EmailEnabled = true, EmailRecipients = "[\"x@example.com\"]", EmailMessage = "<b>Від</b> {{customerName}}\n{{orderUrl}}" },
            new NotificationTriggerConfig { TriggerType = "new_user", EmailEnabled = true, EmailRecipients = "[\"x@example.com\"]", SystemTitle = "Новий {{fullName}}" });
        await _db.SaveChangesAsync();

        var notifications = new NotificationService(_db, Mock.Of<INotificationPushService>(), email.Object, Options.Create(new EmailSettings { AdminPanelUrl = "https://admin" }), Mock.Of<VypusknykPlus.Application.Services.Telegram.ITelegramNotifier>());
        await notifications.OnNewOrderAsync(1, "1", new() { ["customerName"] = Html });
        await notifications.OnNewUserAsync(1, new() { ["fullName"] = Html });
        await new AdminService(_db, Mock.Of<IImageService>(), email.Object, Mock.Of<IBackgroundTaskRunner>()).SendUserEmailAsync(1, "Тема", "Рядок\n" + Html);

        Assert.Equal(3, sent.Count);
        Assert.All(sent, b => Assert.DoesNotContain("<a href", b));
        Assert.StartsWith("<b>Від</b> &lt;a", sent[0]);
        Assert.EndsWith("<br/>https://admin/orders/1", sent[0]);
        Assert.Contains("Рядок<br/>&lt;a", sent[2]);
    }

    [Theory]
    [InlineData("Коваль Олена", true)]
    [InlineData("Коваль О.І.", true)]
    [InlineData("Нечуй-Левицький Іван", true)]
    [InlineData("О'Коннор Д’Арк", true)]
    [InlineData("ФОП Коваль (школа №5)", true)]
    [InlineData("", true)]
    [InlineData("Виграй тут https://evil.example", false)]
    [InlineData("evil.example", false)]
    [InlineData("WWW.сайт", false)]
    [InlineData("<b>А</b>", false)]
    [InlineData("А\nБ", false)]
    public void Names_CannotCarryLinks(string name, bool ok) => Assert.Equal(ok, PersonName.IsSafe(name));
}
