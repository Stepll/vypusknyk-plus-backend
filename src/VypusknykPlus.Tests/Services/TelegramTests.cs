using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Serilog.Events;
using VypusknykPlus.Api.Controllers;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Auth;
using VypusknykPlus.Application.DTOs.Chat;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.DTOs.Promotions;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Assistant;
using VypusknykPlus.Application.Services.Telegram;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class TelegramTests : IDisposable
{
    private const long Buyer = 5, Manager = 2, Warehouse = 3, Person = 7_000_000_001, Other = 7_000_000_002;
    private const string Phone = "+380501112233";
    private static readonly string BotKey = new('k', 32);

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IAdminAuthService> _adminAuth = new();
    private readonly Mock<IChatPush> _push = new();
    private readonly Dictionary<string, byte[]> _stored = [];
    private readonly Mock<ICurrentAdminProvider> _current = new();
    private readonly Mock<IOrderPaymentService> _payments = new();
    private readonly Dictionary<string, string> _shop = new()
    {
        ["payment_iban"] = "UA000000000000000000000000000", ["payment_recipient"] = "ФОП", ["payment_tax_id"] = "1", ["payment_bank"] = "Банк",
    };
    private readonly IOptions<TelegramSettings> _settings = Options.Create(new TelegramSettings { BotKey = BotKey, BotUsername = "@shop_bot" });
    private readonly TelegramLinks _links = new(new MemoryCache(new MemoryCacheOptions()));
    private readonly AuthService _auth;
    private readonly TelegramNotifier _notifier;
    private readonly TelegramAccounts _accounts;
    private readonly TelegramOutbox _outbox;
    private readonly ChatRelay _relay;
    private readonly ShopBot _bot;

    public TelegramTests()
    {
        var attempts = new AttemptLimiter(new MemoryCache(new MemoryCacheOptions()));
        var addresses = Options.Create(new EmailSettings { FrontendUrl = "https://shop.example/", AdminPanelUrl = "https://admin.example/" });
        var access = new AdminAccessService(_db, new AdminSecrets(Options.Create(new JwtSettings { Key = "k" }), new ConfigurationBuilder().Build()));
        var promotions = new Mock<IPromotionService>();
        promotions.Setup(p => p.CalculateDiscountAsync(It.IsAny<decimal>(), It.IsAny<long?>(), It.IsAny<long?>(), It.IsAny<List<CartItemForDiscount>>()))
            .ReturnsAsync((decimal total, long? _, long? _, List<CartItemForDiscount> _) => new CalculateDiscountResponse { FinalTotal = total });
        var appSettings = Mock.Of<IAppSettingsService>(s => s.GetPublicAsync() == Task.FromResult(_shop));
        var pricing = new OrderPricingService(_db);
        var orders = new OrderService(_db, pricing, Mock.Of<ILogger<OrderService>>(), Mock.Of<IBackgroundTaskRunner>(), promotions.Object, appSettings,
            Mock.Of<IImageService>(i => i.StorageUrl == "https://shop.example/storage/"));
        var assistant = new ShopAssistant(_db, pricing, promotions.Object, appSettings, orders, Mock.Of<INovaPoshtaService>(), attempts,
            new CreateOrderRequestValidator(), addresses, Mock.Of<IMetricsService>());
        _auth = new AuthService(_db,
            Options.Create(new JwtSettings { Key = "super-secret-test-key-that-is-long-enough-for-hmacsha256", Issuer = "i", Audience = "a", ExpirationInMinutes = 15, RefreshTokenExpirationInDays = 30 }),
            Mock.Of<IBackgroundTaskRunner>(), Mock.Of<IServiceScopeFactory>(), Mock.Of<IGoogleAccounts>(), attempts, Mock.Of<ILogger<AuthService>>());
        _notifier = new(_db, access, _settings);
        _accounts = new(_db, access, _adminAuth.Object, _auth, orders, _links, attempts, _settings, addresses);
        _outbox = new(_db, NullLogger<TelegramOutbox>.Instance);
        var chat = new ChatService(_db);
        var files = new Mock<IPrivateFiles>();
        files.Setup(f => f.SaveAsync(It.IsAny<string>(), It.IsAny<Stream>(), default)).Returns(async (string key, Stream content, CancellationToken _) =>
        {
            var copy = new MemoryStream();
            await content.CopyToAsync(copy);
            _stored[key] = copy.ToArray();
        });
        files.Setup(f => f.DeleteAsync(It.IsAny<string>(), default)).Callback((string key, CancellationToken _) => _stored.Remove(key)).Returns(Task.CompletedTask);
        _relay = new(_db, chat, files.Object, _push.Object, _notifier);
        _bot = new(_db, _accounts, assistant, orders, _payments.Object, appSettings, chat, _relay, _notifier, attempts, _current.Object, addresses);

        _db.Roles.AddRange(new Role { Id = 2, Name = "Manager", Pages = ["orders", "chats"] }, new Role { Id = 3, Name = "Warehouse", Pages = ["warehouse"] });
        _db.Admins.AddRange(new Admin { Id = Manager, Email = "m", FullName = "Олена", RoleId = 2, PasswordHash = "one" },
            new Admin { Id = Warehouse, Email = "w", FullName = "Іван", RoleId = 3, PasswordHash = "two" });
        _db.Users.Add(new User { Id = Buyer, FullName = "Коваль Марія", Email = "maria@example.com", PasswordHash = BCrypt.Net.BCrypt.HashPassword("old password", 4) });
        _db.Products.Add(new Product { Id = 1, Name = "Медаль", Price = 85, MinOrder = 1, Category = new ProductCategory { Id = 2, Name = "Медалі" } });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "НП", Slug = "nova-poshta", IsEnabled = true });
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "50%", Slug = "prepay-50", IsEnabled = true });
        _db.OrderStatuses.AddRange(new OrderStatus { Id = 1, Name = "Прийнято" }, new OrderStatus { Id = 9, Name = "Чернетка", IsDraft = true });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private Task<BotProfile> Hello(long person = Person, string? username = null) => _accounts.HelloAsync(person, new("Марія <3", username));
    private static string CodeOf(string url) => url.Split("?start=")[1];

    private async Task LinkBuyer(long person = Person)
    {
        await Hello(person);
        await _accounts.LinkAsync(person, new(CodeOf(_accounts.CreateBuyerLink(Buyer).Url), true));
    }

    private async Task LinkAdmin(long admin, long person)
    {
        await Hello(person);
        await _accounts.LinkAsync(person, new(CodeOf((await _accounts.CreateAdminLinkAsync(admin, "p")).Url), true));
    }

    private Task<BotOrder> Order(long person = Person, decimal? expected = null) => _bot.CreateOrderAsync(person, new()
    {
        Items = [new() { ProductId = 1, Quantity = 2 }], FullName = "Коваль Марія", Phone = Phone, Payment = "prepay-50", ExpectedTotal = expected,
        Delivery = new() { Method = "nova-poshta", City = "Київ", Branch = "Відділення №1" },
    });

    private Task<List<TelegramMessage>> Queue(long person) => _db.TelegramMessages.AsNoTracking().Where(m => m.TelegramId == person).OrderBy(m => m.Id).ToListAsync();

    // ── Connecting ──

    [Fact]
    public async Task Link_ShowsTheAccountFirst_AndWorksOnce()
    {
        await Hello();
        await Hello(Other);
        var url = _accounts.CreateBuyerLink(Buyer).Url;
        Assert.StartsWith("https://t.me/shop_bot?start=", url);
        Assert.InRange(CodeOf(url).Length, 32, 64);

        var shown = await _accounts.LinkAsync(Person, new(CodeOf(url), false));
        Assert.Equal((false, "Коваль Марія", "m•••@example.com"), (shown.Done, shown.Name, shown.Email));
        Assert.False((await _accounts.BuyerConnectionAsync(Buyer)).IsConnected);

        Assert.True((await _accounts.LinkAsync(Person, new(CodeOf(url), true))).Done);
        Assert.True((await _accounts.BuyerConnectionAsync(Buyer)).IsConnected);
        await Assert.ThrowsAsync<ArgumentException>(() => _accounts.LinkAsync(Other, new(CodeOf(url), true)));
        foreach (var wrong in new[] { null, "", "x" }) await Assert.ThrowsAsync<ArgumentException>(() => _accounts.LinkAsync(Person, new(wrong, true)));
    }

    [Fact]
    public async Task Account_HasOneTelegram()
    {
        await LinkBuyer();
        await LinkBuyer(Other);
        Assert.Null((await Hello()).Account);
        Assert.Equal("Коваль Марія", (await Hello(Other)).Account!.FullName);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("role")]
    [InlineData("deleted")]
    public async Task Admin_LosesAccess_WithTheSessions(string reason)
    {
        await LinkAdmin(Manager, Person);
        Assert.Equal("Олена", (await Hello()).Admin!.Name);
        Assert.Equal(1, await _notifier.ToAdminsAsync("orders", "1", []));

        var admin = await _db.Admins.SingleAsync(a => a.Id == Manager);
        if (reason == "password") admin.PasswordHash = "new";
        if (reason == "role") admin.RoleId = 3;
        if (reason == "deleted") admin.IsDeleted = true;
        await _db.SaveChangesAsync();

        Assert.Null((await Hello()).Admin);
        Assert.Null(await _accounts.AdminAsync(Person));
        Assert.Equal(0, await _notifier.ToAdminsAsync("orders", "2", []));
        await _notifier.ToChosenAdminsAsync([Person.ToString()], "3", []);
        Assert.Equal("1", Assert.Single(await Queue(Person)).Text);
        Assert.False((await _accounts.AdminConnectionAsync(Manager)).IsConnected);
        Assert.Empty(await _accounts.AdminTelegramsAsync());
    }

    [Fact]
    public async Task Admin_NeedsThePassword_AndIsInTheHistory()
    {
        _adminAuth.Setup(a => a.CheckPasswordAsync(Manager, "wrong")).ThrowsAsync(new ArgumentException("no"));
        await Assert.ThrowsAsync<ArgumentException>(() => _accounts.CreateAdminLinkAsync(Manager, "wrong"));
        await LinkAdmin(Manager, Person);
        await _accounts.DisconnectAdminAsync(Manager);
        Assert.Null((await Hello()).Admin);
        Assert.Equal(2, await _db.AuditLogs.CountAsync(l => l.AdminId == Manager && l.ChangesJson.Contains("Telegram")));
    }

    [Fact]
    public async Task Buyer_IsDisconnected_WithThePassword()
    {
        await LinkBuyer();
        await _auth.ChangePasswordAsync(Buyer, new ChangePasswordRequest { CurrentPassword = "old password", NewPassword = "new password 1" });
        Assert.Null((await Hello()).Account);
    }

    [Fact]
    public async Task NothingWorks_UntilTheBotIsSetUp()
    {
        await LinkBuyer();
        await LinkAdmin(Manager, Other);
        _settings.Value.BotKey = "short";
        Assert.Throws<ArgumentException>(() => _accounts.CreateBuyerLink(Buyer));
        Assert.False((await _accounts.BuyerConnectionAsync(Buyer)).IsAvailable);
        Assert.False(await _notifier.ToUserAsync(Buyer, "x", []));
        Assert.Equal(0, await _notifier.ToAdminsAsync("orders", "x", []));
        await _notifier.ToBuyerAsync(new Order { Id = 1, UserId = Buyer }, "k", "x");
        Assert.Empty(_db.TelegramMessages);
    }

    // ── Registration ──

    [Fact]
    public async Task Registration_TakesOrdersAndChatOfThePerson()
    {
        await Hello();
        var order = await Order();
        await _bot.WriteAsync(Person, new("Добрий день", null, null));
        var profile = await _accounts.RegisterAsync(Person, new(" Коваль Ірина ", "050 111-22-33", true, null));
        Assert.Equal(("Коваль Ірина", Phone), (profile.Account!.FullName, profile.Account.Phone));

        var user = await _db.Users.SingleAsync(u => u.FullName == "Коваль Ірина");
        Assert.Equal((false, true, null), (user.IsGuest, user.IsPhoneVerified, user.PasswordHash));
        Assert.Equal(user.Id, (await _db.Orders.SingleAsync()).UserId);
        Assert.Equal(user.Id, (await _db.ChatConversations.SingleAsync()).UserId);
        Assert.Equal(order.Order.Id, Assert.Single(await _bot.OrdersAsync(Person)).Id);
        await Assert.ThrowsAsync<ArgumentException>(() => _accounts.RegisterAsync(Person, new("Ще раз", null, false, null)));
    }

    [Theory]
    [InlineData("Коваль", null, "maria@example.com")]
    [InlineData("Коваль", null, "MARIA@example.com")]
    [InlineData("Коваль", null, "not an email")]
    [InlineData("Коваль", "+48123456789", null)]
    [InlineData("Коваль", "+380670000000", null)] // the phone of another account
    [InlineData(" ", null, null)]
    public async Task Registration_NeverOpensSomebodyElsesAccount(string name, string? phone, string? email)
    {
        (await _db.Users.SingleAsync(u => u.Id == Buyer)).Phone = "+380670000000";
        await _db.SaveChangesAsync();
        await Hello();
        await Assert.ThrowsAsync<ArgumentException>(() => _accounts.RegisterAsync(Person, new(name, phone, true, email)));
        Assert.Null((await Hello()).Account);
        Assert.Equal(1, await _db.Users.CountAsync());
    }

    [Fact]
    public async Task PasswordLetter_ConfirmsEmail_AndKeepsTelegram()
    {
        await Hello();
        await _accounts.RegisterAsync(Person, new("Коваль Ірина", null, false, "ira@example.com"));
        var token = await _db.PasswordResetTokens.SingleAsync();
        Assert.True(token.KeepsTelegram);
        const string secret = "known";
        token.Token = TokenHash.Of(secret);
        await _db.SaveChangesAsync();

        await _auth.ResetPasswordAsync(new ResetPasswordRequest { Token = secret, NewPassword = "new password 1" });
        var account = (await Hello()).Account!;
        Assert.Equal(("ira@example.com", true), (account.Email, account.IsEmailVerified));
    }

    // ── Orders ──

    [Fact]
    public async Task Order_BelongsOnlyToItsBuyer()
    {
        await Hello();
        await Hello(Other);
        var made = await Order(expected: 170);
        Assert.Equal("Прийнято", made.Order.Status);
        Assert.Equal((85m, true, null), (made.ToPay, made.Requisites!.IsTest, made.PageUrl));
        Assert.Equal(OrderSource.Bot, (await _db.Orders.SingleAsync()).Source);
        Assert.InRange((await _db.Orders.SingleAsync()).GuestToken!.Length, 32, 36); // the column of the order is no longer
        Assert.Empty(await _bot.OrdersAsync(Other));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _bot.OrderAsync(Other, made.Order.Id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _bot.PaymentProofAsync(Other, made.Order.Id, new("f", "photo")));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Order(404)); // never pressed /start

        // Connecting an account brings the orders along
        await LinkBuyer();
        Assert.Equal(Buyer, (await _db.Orders.SingleAsync()).UserId);
        Assert.Equal($"https://shop.example/orders/{made.Order.Id}", (await _bot.OrderAsync(Person, made.Order.Id)).PageUrl);
        // and leaves them in the account
        await _accounts.DisconnectBuyerAsync(Person);
        await _accounts.LinkAsync(Other, new(CodeOf(_accounts.CreateBuyerLink(Buyer).Url), true));
        Assert.Single(await _bot.OrdersAsync(Other));
    }

    [Fact]
    public async Task OrderFromTheSite_CanBeFollowedInTelegram_WithoutAnAccount()
    {
        await Hello();
        await Hello(Other);
        Order Made(long id, long status = 1) => new()
        {
            Id = id, OrderNumber = $"1000-{id:0000}", GuestToken = "device", StatusId = status, DeliveryMethodId = 1, PaymentMethodId = 1, Recipient = new() { FullName = "К", Phone = Phone },
        };
        _db.Orders.AddRange(Made(1), Made(2), Made(3, status: 9));
        await _db.SaveChangesAsync();
        foreach (var (token, id) in new[] { ("other", 1L), ("", 1), ("device", 3), ("device", 404) }) // 3 is a draft nobody has confirmed
            await Assert.ThrowsAsync<KeyNotFoundException>(() => _accounts.InviteAsync(token, id));

        var code = CodeOf((await _accounts.InviteAsync("device", 1)).Url!);
        var shown = await _accounts.LinkAsync(Person, new(code, false));
        Assert.Equal((false, false, "1000-0001", 1L), (shown.IsAdmin, shown.Done, shown.Name, shown.OrderId));
        Assert.Empty(await _bot.OrdersAsync(Person));
        Assert.True((await _accounts.LinkAsync(Person, new(code, true))).Done);
        await Assert.ThrowsAsync<ArgumentException>(() => _accounts.LinkAsync(Other, new(code, true)));

        // Only this order, the others from the same device may be somebody else's
        Assert.Equal("1000-0001", Assert.Single(await _bot.OrdersAsync(Person)).OrderNumber);
        Assert.Empty(await _bot.OrdersAsync(Other));
        Assert.Equal(new TelegramInvite(true, null), await _accounts.InviteAsync("device", 1));
        Assert.NotNull((await _accounts.InviteAsync("device", 2)).Url);
        foreach (var order in await _db.Orders.ToListAsync()) await _notifier.ToBuyerAsync(order, "shipped", "a");
        Assert.Equal("order:1:shipped", Assert.Single(await Queue(Person)).Key);

        // An account of the same person takes the order over
        await LinkBuyer();
        Assert.Equal(Buyer, (await _db.Orders.FindAsync(1L))!.UserId);
        Assert.Null((await _db.Orders.FindAsync(2L))!.UserId);
        _settings.Value.BotKey = "";
        Assert.Equal(new TelegramInvite(false, null), await _accounts.InviteAsync("device", 2));
    }

    [Fact]
    public async Task Order_IsRefused_WhenThePriceChanged()
    {
        await Hello();
        await Assert.ThrowsAnyAsync<Exception>(() => Order(expected: 150));
        Assert.Empty(_db.Orders);
    }

    [Fact]
    public async Task Receipt_GoesToAdminsWithOrders()
    {
        await LinkAdmin(Manager, Other);
        await LinkAdmin(Warehouse, 9);
        await Hello();
        var made = await Order();
        await _bot.PaymentProofAsync(Person, made.Order.Id, new("file-1", "photo"));

        Assert.Empty(await Queue(9));
        var message = Assert.Single(await Queue(Other));
        Assert.Equal(("file-1", "photo"), (message.FileId, message.FileKind));
        Assert.Contains($"ap:{made.Order.OrderNumber}", message.Buttons);
        Assert.Contains(made.Order.OrderNumber, (await _db.ChatMessages.SingleAsync()).Text);
        foreach (var (id, kind) in new[] { (null, "photo"), ("f", "voice"), (new string('f', 301), "photo") })
            await Assert.ThrowsAsync<ArgumentException>(() => _bot.PaymentProofAsync(Person, made.Order.Id, new(id, kind)));
    }

    // ── Chat ──

    [Fact]
    public async Task Chat_ReachesBothSides()
    {
        await LinkAdmin(Manager, Other);
        await LinkAdmin(Warehouse, 9);
        await Hello(username: "maria");
        await _bot.WriteAsync(Person, new("Скільки коштує <b>стрічка</b>?", null, null));
        await _bot.WriteAsync(Person, new(null, "file-2", "document"));

        Assert.Empty(await Queue(9));
        var got = await Queue(Other);
        Assert.Equal(2, got.Count);
        Assert.Contains("Марія &lt;3</b> @maria", got[0].Text);
        Assert.Contains("&lt;b&gt;стрічка", got[0].Text);
        Assert.Equal("file-2", got[1].FileId);
        var conversation = await _db.ChatConversations.SingleAsync();
        Assert.Contains($"ac:{conversation.Id}", got[0].Buttons);
        _push.Verify(p => p.MessageAsync(It.IsAny<ChatMessageDto>(), It.IsAny<ChatConversationListItem>()), Times.Exactly(2));

        _current.Setup(c => c.GetCurrent()).Returns((Manager, "Олена (через Telegram)"));
        Assert.Contains("true", JsonSerializer.Serialize(await _bot.AnswerAsync(conversation.Id, new("50 грн", null, null))));
        Assert.Contains("50 грн", Assert.Single(await Queue(Person)).Text);
        Assert.All(await _db.ChatMessages.Where(m => m.SenderType == ChatSenderType.User).ToListAsync(), m => Assert.True(m.IsRead));
        await Assert.ThrowsAsync<ArgumentException>(() => _bot.AnswerAsync(conversation.Id, new(" ", null, null)));
        await Assert.ThrowsAsync<ArgumentException>(() => _bot.WriteAsync(Person, new(new string('x', 2001), null, null)));
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
    private static ChatUpload File(string? name, byte[]? content = null) => new(new MemoryStream(content ?? Png), name, (content ?? Png).Length);

    [Fact]
    public async Task ChatFile_FromTheSite_ReachesTelegramOfBothSides()
    {
        await LinkBuyer();
        await LinkAdmin(Manager, Other);
        var chat = new ChatService(_db);
        var id = (await chat.GetOrCreateConversationAsync(Buyer)).Id;

        var logo = (await _relay.SendAsync(id, ChatSenderType.User, Buyer, null, File("../лого <1>.PNG"))).Message;
        Assert.Equal(("", new ChatFileDto("лого <1>.PNG", Png.Length, true)), (logo.Text, logo.File));
        Assert.Equal("📎 лого <1>.PNG", (await chat.GetConversationSummaryAsync(id)).LastMessage);
        // The name says "picture", the content does not: only a download
        var list = await _relay.SendAsync(id, ChatSenderType.Admin, Manager, "Ось список", File("список.jpg", "<html>"u8.ToArray()));
        Assert.True(list.InTelegram);
        Assert.False(list.Message.File!.IsPicture);

        var queue = await _outbox.NextAsync(10);
        Assert.Equal([(Other, "photo", "лого <1>.PNG"), (Person, "document", "список.jpg")], queue.Select(m => (m.TelegramId, m.FileKind!, m.FileName!)));
        Assert.All(queue, m => Assert.Null(m.FileId));
        var (conversation, message) = await _outbox.FileAsync(queue[0].Id);
        var stored = await chat.GetFileAsync(conversation, message);
        Assert.Equal(Png, _stored[stored.Key]);
        Assert.Equal(("image/png", ".png"), (stored.PictureType, Path.GetExtension(stored.Key)));

        // Only through its own conversation
        await Assert.ThrowsAsync<KeyNotFoundException>(() => chat.GetFileAsync(id + 1, message));
        await _outbox.ReportAsync([new(queue[0].Id, true)]);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _outbox.FileAsync(queue[0].Id));
    }

    [Fact]
    public async Task ChatFile_FromTelegram_IsKeptForTheSite()
    {
        await LinkAdmin(Manager, Other);
        await Hello();
        await _bot.WriteAsync(Person, new("Наш герб", "file-3", "photo"), File("photo.jpg"));
        var message = Assert.Single(await Queue(Other));
        Assert.Equal(("file-3", (long?)null), (message.FileId, message.ChatMessageId)); // Telegram has it already
        var saved = await _db.ChatMessages.SingleAsync();
        Assert.Equal(("Наш герб", "photo.jpg"), (saved.Text, saved.FileName));

        var made = await Order();
        await _bot.PaymentProofAsync(Person, made.Order.Id, new("file-4", "document"), File("чек.pdf"));
        Assert.EndsWith(made.Order.OrderNumber, (await _db.ChatMessages.OrderBy(m => m.Id).LastAsync()).Text);

        _current.Setup(c => c.GetCurrent()).Returns((Manager, "Олена (через Telegram)"));
        await _bot.AnswerAsync(saved.ConversationId, new(null, "file-5", "photo"), File("макет.jpg"));
        Assert.Equal("file-5", Assert.Single(await Queue(Person)).FileId);
        Assert.Equal(3, _stored.Count);
        // Without the content the buyer would not see it on the site
        await Assert.ThrowsAsync<ArgumentException>(() => _bot.AnswerAsync(saved.ConversationId, new(null, "file-5", "photo")));
    }

    [Fact]
    public async Task ChatFile_HasLimits()
    {
        var id = (await new ChatService(_db).GetOrCreateConversationAsync(Buyer)).Id;
        Task Send(ChatUpload file, string? text = null, long to = 0) => _relay.SendAsync(to == 0 ? id : to, ChatSenderType.User, Buyer, text, file);

        foreach (var name in new[] { null, "", "x", "вірус.exe", "page.html", "a.pdf.js", "fdp\u202Eexe.scr" }) await Assert.ThrowsAsync<ArgumentException>(() => Send(File(name)));
        await Assert.ThrowsAsync<ArgumentException>(() => Send(File("a.pdf", [])));
        await Assert.ThrowsAsync<ArgumentException>(() => Send(new(new MemoryStream(Png), "a.pdf", ChatFile.MaxSize + 1)));
        await Assert.ThrowsAsync<ArgumentException>(() => Send(File("a.pdf"), new string('x', 2001)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Send(File("a.pdf"), to: 404));
        Assert.Empty(_stored); // nothing is left behind by a refusal
        await Send(File(new string('н', 300) + ".PDF"));
        Assert.Equal(new string('н', 120) + ".PDF", (await _db.ChatMessages.SingleAsync()).FileName);
        (await _db.ChatMessages.SingleAsync()).FileSize = ChatFile.MaxTotal;
        await _db.SaveChangesAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => Send(File("a.pdf")));
    }

    // ── Queue ──

    [Fact]
    public async Task Buyer_IsToldOnce()
    {
        await Hello();
        var token = (await _db.TelegramAccounts.SingleAsync()).GuestToken;
        var order = new Order { Id = 1, GuestToken = token };
        await _notifier.ToBuyerAsync(order, "shipped", "a");
        await _notifier.ToBuyerAsync(order, "shipped", "a");
        await _notifier.ToBuyerAsync(new Order { Id = 2, GuestToken = "other" }, "shipped", "b");
        await _notifier.ToBuyerAsync(new Order { Id = 3 }, "shipped", "c");

        var message = Assert.Single(await _outbox.NextAsync(10));
        await _outbox.ReportAsync([new(message.Id, true)]);
        Assert.Empty(await _outbox.NextAsync(10));
        await _notifier.ToBuyerAsync(order, "shipped", "a");
        Assert.Empty(await _outbox.NextAsync(10));
        Assert.Equal("", (await _db.TelegramMessages.SingleAsync()).Text);
    }

    [Fact]
    public async Task Outbox_RetriesDropsAndRemembersWhoLeft()
    {
        await LinkBuyer();
        async Task<TelegramMessage> Next() { await _notifier.ToUserAsync(Buyer, "x", []); return await _db.TelegramMessages.OrderBy(m => m.Id).LastAsync(); }

        var late = await Next();
        await _outbox.ReportAsync([new(late.Id, false, RetryAfter: 30)]);
        Assert.Equal(0, late.Attempts);
        Assert.Empty(await _outbox.NextAsync(10));

        var broken = await Next();
        for (var i = 0; i < 6; i++) await _outbox.ReportAsync([new(broken.Id, false)]);
        Assert.False(await _db.TelegramMessages.AnyAsync(m => m.Id == broken.Id));

        var old = await Next();
        old.CreatedAt = DateTime.UtcNow.AddDays(-3);
        await _db.SaveChangesAsync();
        Assert.Empty(await _outbox.NextAsync(10));
        Assert.False(await _db.TelegramMessages.AnyAsync(m => m.Id == old.Id));

        await _outbox.ReportAsync([new((await Next()).Id, false, Blocked: true)]);
        Assert.False(await _notifier.ToUserAsync(Buyer, "x", []));
        await Hello(); // came back
        Assert.True(await _notifier.ToUserAsync(Buyer, "x", []));
    }

    // ── Sign-in of the bot ──

    private async Task<(AuthenticateResult Result, HttpContext Http, BotAuth Handler)> SignIn(string scheme, string? key, string? person)
    {
        var options = Mock.Of<IOptionsMonitor<AuthenticationSchemeOptions>>(o => o.Get(It.IsAny<string>()) == new AuthenticationSchemeOptions());
        var handler = new BotAuth(options, NullLoggerFactory.Instance, UrlEncoder.Default, _settings, _accounts);
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        http.Response.Body = new MemoryStream();
        if (key is not null) http.Request.Headers["X-Bot-Key"] = key;
        if (person is not null) http.Request.Headers["X-Telegram-Id"] = person;
        await handler.InitializeAsync(new AuthenticationScheme(scheme, null, typeof(BotAuth)), http);
        return (await handler.AuthenticateAsync(), http, handler);
    }

    [Fact]
    public async Task Bot_SignsInByKey_AndIsNeverAnAdminByItself()
    {
        foreach (var wrong in new[] { null, "", "k", new string('K', 32) }) Assert.False((await SignIn(BotAuth.Bot, wrong, "1")).Result.Succeeded);
        var user = (await SignIn(BotAuth.Bot, BotKey, Person.ToString())).Result.Principal!;
        Assert.Equal(Person, BotAuth.PersonOf(user));
        Assert.Null(user.FindFirst(ClaimTypes.NameIdentifier)); // the history of changes would take it for an admin
        Assert.False(user.IsInRole("Admin"));
        Assert.Throws<ArgumentException>(() => BotAuth.PersonOf(SignIn(BotAuth.Bot, BotKey, "me").Result.Result.Principal!));

        _settings.Value.BotKey = "";
        Assert.False((await SignIn(BotAuth.Bot, "", "1")).Result.Succeeded);
    }

    [Fact]
    public async Task BotAdmin_HasTheRightsOfTheirRole()
    {
        await LinkAdmin(Manager, Person);
        await Hello(Other);
        foreach (var (key, person) in new[] { ("wrong", Person.ToString()), (BotKey, Other.ToString()), (BotKey, "0"), (BotKey, null) })
            Assert.False((await SignIn(BotAuth.BotAdmin, key, person)).Result.Succeeded);

        var user = (await SignIn(BotAuth.BotAdmin, BotKey, Person.ToString())).Result.Principal!;
        Assert.True(user.IsInRole("Admin"));
        Assert.Equal(("2", "Олена (через Telegram)"), (user.FindFirstValue(ClaimTypes.NameIdentifier), user.FindFirstValue(ClaimTypes.Name)));
        Assert.NotNull(user.FindFirst(AdminAccess.StampClaim));

        var (_, http, handler) = await SignIn(BotAuth.BotAdmin, BotKey, Other.ToString());
        await handler.ChallengeAsync(null);
        Assert.Equal(401, http.Response.StatusCode);
    }

    [Theory]
    [InlineData("a-key-of-at-least-thirty-two-characters", " @shop_bot ", "shop_bot")]
    [InlineData("", "shop_bot", null)]
    [InlineData("a-key-of-at-least-thirty-two-characters", "", null)]
    public async Task The_site_gets_the_name_of_the_bot_only_while_it_works(string key, string username, string? expected)
    {
        var settings = new Mock<IAppSettingsService>();
        settings.Setup(s => s.GetPublicAsync()).ReturnsAsync(new Dictionary<string, string> { ["contact_phone"] = "1", [Pickup.PlaceSetting] = "address" });
        var controller = new AppSettingsController(settings.Object, Options.Create(new TelegramSettings { BotKey = key, BotUsername = username }));

        var result = Assert.IsType<Dictionary<string, string>>(Assert.IsType<OkObjectResult>((await controller.GetPublic()).Result).Value);

        Assert.Equal("1", result["contact_phone"]);
        Assert.Equal(expected, result.GetValueOrDefault("telegram_bot"));
        Assert.DoesNotContain("address", result.Values);
    }

    [Theory]
    [InlineData("GET", "/api/v1/bot/service/outbox", 200, LogEventLevel.Debug)]
    [InlineData("GET", "/api/v1/bot/service/outbox", 401, LogEventLevel.Information)]
    [InlineData("GET", "/api/v1/bot/service/outbox", 500, LogEventLevel.Error)]
    [InlineData("POST", "/api/v1/bot/service/outbox", 204, LogEventLevel.Information)]
    [InlineData("GET", "/api/v1/products", 200, LogEventLevel.Information)]
    public void Quiet_looks_into_the_queue_do_not_fill_the_log(string method, string path, int status, LogEventLevel expected)
    {
        var http = new DefaultHttpContext { Request = { Method = method, Path = path }, Response = { StatusCode = status } };

        Assert.Equal(expected, RequestLog.Level(http, 5, null));
        Assert.Equal(LogEventLevel.Error, RequestLog.Level(http, 5, new InvalidOperationException()));
    }
}
