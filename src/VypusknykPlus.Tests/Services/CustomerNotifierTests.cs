using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class CustomerNotifierTests
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IEmailService> _email = new();
    private readonly Mock<VypusknykPlus.Application.Services.Telegram.ITelegramNotifier> _telegram = new();
    private readonly List<(string To, string Subject, string Body)> _sent = [];
    private readonly CustomerNotifier _sut;

    public CustomerNotifierTests()
    {
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "50%", Slug = PaymentMethod.Prepay50 });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "Укрпошта", Slug = "ukrposhta" });
        _db.Users.AddRange(new User { Id = 1, FullName = "a", Email = "account@example.com" }, new User { Id = 2, FullName = "b", IsGuest = true });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 3, Name = "Самовивіз у Вінниці", Slug = Pickup.Slug });
        Add(7, "buyer@example.com", 2);
        Add(8, null, 1);
        Add(9, null, 2);
        _db.OrderPayments.Add(new OrderPayment { Id = 1, OrderId = 7, Amount = 751 });
        _db.SaveChanges();

        _email.Setup(e => e.SendRawEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string to, string subject, string body) => _sent.Add((to, subject, body))).Returns(Task.CompletedTask);
        var settings = new Mock<IAppSettingsService>();
        settings.Setup(s => s.GetPublicAsync()).ReturnsAsync(new Dictionary<string, string> { ["production_days"] = "9", [Pickup.PlaceSetting] = "вул. <Тестова>, 1" });
        _sut = new CustomerNotifier(_db, _email.Object, settings.Object, Options.Create(new EmailSettings { FrontendUrl = "https://shop/" }), _telegram.Object);
    }

    private void Add(long id, string? email, long userId) => _db.Orders.Add(new Order
    {
        Id = id, OrderNumber = $"ВП-{id}", Email = email, UserId = userId, Total = 1501, PaymentMethodId = 1, DeliveryMethodId = 1,
        Recipient = new() { FullName = "<b>Оля</b>", Phone = "1" }, Delivery = new() { PostalCode = "21000" },
    });

    [Fact]
    public async Task Production_IsSentOnce_WithDays_ToGuestAndAccount()
    {
        await _sut.StatusChangedAsync(7, "Виробництво");
        await _sut.StatusChangedAsync(7, "Виробництво");
        await _sut.StatusChangedAsync(8, "Виробництво");
        await _sut.StatusChangedAsync(9, "Виробництво");

        Assert.Equal(["buyer@example.com", "account@example.com"], _sent.Select(s => s.To));
        Assert.Contains("<strong>1–9</strong>", _sent[0].Body);
        Assert.DoesNotContain("<b>Оля", _sent[0].Body);
        Assert.DoesNotContain("https://shop", _sent[0].Body);
        Assert.Contains("https://shop/orders/8", _sent[1].Body);
        Assert.Equal(2, await _db.CustomerEmails.CountAsync());
    }

    [Theory]
    [InlineData("Прийнято", false, false)]
    [InlineData("Доставлено", false, false)]
    [InlineData("Відправлено", false, true)]
    [InlineData("Відправлено", true, false)] // the waybill has its own e-mail
    public async Task Shipped_OnlyWithoutWaybill(string status, bool waybill, bool sent)
    {
        if (waybill) _db.OrderWaybills.Add(new OrderWaybill { OrderId = 7, Number = "1" });
        await _db.SaveChangesAsync();

        await _sut.StatusChangedAsync(7, status);
        Assert.Equal(sent, _sent.Count == 1);
        if (sent) Assert.Contains("21000", _sent[0].Body);
    }

    [Fact]
    public async Task TrackingNumber_AddedAndCorrected_IsSentOncePerNumber()
    {
        var order = await _db.Orders.FirstAsync(o => o.Id == 7);
        await _sut.StatusChangedAsync(7, "Відправлено");
        foreach (var number in new[] { "0500123456789", "0500123456789", "0500123456780" })
        {
            order.TrackingNumber = number;
            await _db.SaveChangesAsync();
            await _sut.StatusChangedAsync(7, "Відправлено");
        }

        Assert.Equal(3, _sent.Count);
        Assert.Contains("менеджера", _sent[0].Body);
        Assert.Contains("barcode=0500123456789", _sent[1].Body);
        Assert.DoesNotContain("менеджера", _sent[1].Body);
        Assert.Contains("barcode=0500123456780", _sent[2].Body);
    }

    [Fact]
    public async Task Pickup_TellsWhereToComeAndWhatToPay()
    {
        (await _db.Orders.FirstAsync(o => o.Id == 7)).DeliveryMethodId = 3;
        await _db.SaveChangesAsync();

        await _sut.OrderPlacedAsync(7);
        _email.Verify(e => e.SendOrderConfirmationEmailAsync("buyer@example.com", It.Is<OrderEmail>(o => o.PickupPlace == "вул. <Тестова>, 1")), Times.Once);
        await _sut.PaymentReceivedAsync(7, 1);
        await _sut.StatusChangedAsync(7, "Виробництво");
        await _sut.StatusChangedAsync(7, "Відправлено");
        await _sut.StatusChangedAsync(7, "Відправлено");

        Assert.Equal(3, _sent.Count);
        Assert.All(_sent, s => Assert.DoesNotContain("накладним", s.Body));
        Assert.All(_sent, s => Assert.DoesNotContain("осилк", s.Body));
        Assert.Contains("готове", _sent[2].Subject);
        Assert.Contains("Вінниця, вул. &lt;Тестова&gt;, 1", _sent[2].Body);
        Assert.Contains("750 грн", _sent[2].Body);
    }

    [Theory]
    [InlineData("prepay-50", 751, false, "750 грн</strong> і доставку")]
    [InlineData("prepay-50", 751, true, "750 грн</strong>.")]
    [InlineData("prepay-50", 1501, false, "Доставку ви оплачуєте")]
    [InlineData("prepay-100", 0, false, "Доставку ви оплачуєте")]
    [InlineData("prepay-100", 1501, true, null)]
    public void ShippedText_SaysWhatToPayOnReceipt(string slug, decimal paid, bool free, string? expected)
    {
        var text = CustomerNotifier.ShippedText(new Order
        {
            Total = 1501, FreeDelivery = free, TrackingNumber = "0500123456789", DeliveryMethod = new() { Name = "Укрпошта" },
            PaymentMethod = new() { Slug = slug }, Payments = [new() { Amount = paid }],
        });
        if (expected is null) Assert.DoesNotContain("отриманні", text);
        else Assert.Contains(expected, text);
    }

    [Fact]
    public async Task FailedSending_CanBeRepeated()
    {
        _email.Setup(e => e.SendRawEmailAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).ThrowsAsync(new InvalidOperationException());
        await Assert.ThrowsAsync<InvalidOperationException>(() => _sut.StatusChangedAsync(7, "Виробництво"));
        Assert.Empty(_db.CustomerEmails);
    }

    [Fact]
    public async Task Payment_And_Confirmation()
    {
        await _sut.PaymentReceivedAsync(7, 1);
        await _sut.PaymentReceivedAsync(7, 99);
        Assert.Contains("751 грн", Assert.Single(_sent).Body);
        Assert.Contains("750 грн</strong>, ви сплатите накладним", _sent[0].Body);

        await _sut.OrderPlacedAsync(7);
        _email.Verify(e => e.SendOrderConfirmationEmailAsync("buyer@example.com", It.Is<OrderEmail>(o => o.Total == 1501 && o.PaymentSlug == "prepay-50")), Times.Once);
    }

    [Theory]
    [InlineData("prepay-50", 700, "залишилося сплатити на рахунок <strong>51 грн")]
    [InlineData("prepay-50", 1501, "оплачене повністю")]
    [InlineData("prepay-100", 1500, "залишилося сплатити на рахунок <strong>1 грн")]
    [InlineData("cod", 100, "<strong>1401 грн</strong>, ви сплатите")]
    public void PaymentText_SaysWhatIsLeft(string slug, decimal paid, string expected) =>
        Assert.Contains(expected, CustomerNotifier.PaymentText(new Order
        {
            Total = 1501, PaymentMethod = new() { Slug = slug }, Payments = [new() { Amount = paid }],
        }, paid));

    [Fact]
    public void ProductionDays_AreARange_AndOneNumberInPeakSeason()
    {
        static string Days(params (string Key, string Value)[] settings) => CustomerNotifier.ProductionDays(settings.ToDictionary(s => s.Key, s => s.Value));
        Assert.Equal("1–5", Days());
        Assert.Equal("2–7", Days(("production_days_from", "2"), ("production_days", "7")));
        Assert.Equal("3", Days(("production_days_from", "3"), ("production_days", "3")));
        Assert.Equal("7", Days(("production_days_from", "0"), ("production_days", "7")));
        Assert.Equal("12", Days(("peak_season_mode", "true"), ("production_days_peak", "12")));
    }
}
