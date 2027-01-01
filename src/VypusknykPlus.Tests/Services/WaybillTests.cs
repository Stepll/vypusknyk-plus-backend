using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class WaybillTests
{
    private const string Sender = """ "sender":{"cityRef":"city-1","warehouseRef":"wh-36"} """;

    /// <summary>Answers like Nova Poshta and remembers what was asked.</summary>
    private sealed class FakeNovaPoshta : HttpMessageHandler
    {
        public Dictionary<string, JsonElement> Calls { get; } = [];
        public int StatusCode { get; set; } = 1;
        public string Label { get; set; } = "%PDF-1.4";
        public string? LabelUrl { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Get)
            {
                LabelUrl = request.RequestUri!.ToString();
                return Reply(Label);
            }
            var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
            var method = json.GetProperty("modelName").GetString() + "." + json.GetProperty("calledMethod").GetString();
            Calls[method] = json.GetProperty("methodProperties");
            return Reply(method switch
            {
                "Counterparty.getCounterparties" => """{"success":true,"data":[{"Ref":"s1","Description":"Тест","OwnershipFormDescription":"ФОП"}]}""",
                "Counterparty.getCounterpartyContactPersons" => """{"success":true,"data":[{"Ref":"c1","Description":"Тест Т","Phones":"380500000001"}]}""",
                "Counterparty.save" => """{"success":true,"data":[{"Ref":"r1","ContactPerson":{"success":true,"data":[{"Ref":"rc1"}]}}]}""",
                "InternetDocument.save" => """{"success":true,"data":[{"Ref":"doc-1","CostOnSite":95.5,"EstimatedDeliveryDate":"28.12.2026","IntDocNumber":"20450000000001"}]}""",
                "InternetDocument.delete" => """{"success":true,"data":[{"Ref":"doc-1"}]}""",
                "TrackingDocument.getStatusDocuments" =>
                    $$"""{"success":true,"data":[{"Number":"20450000000001","StatusCode":"{{StatusCode}}","Status":"статус {{StatusCode}}"}]}""",
                "InternetDocument.getDocumentPrice" => """{"success":true,"data":[{"Cost":96.5,"CostRedelivery":46}]}""",
                _ => throw new InvalidOperationException(method),
            });
        }

        private static HttpResponseMessage Reply(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    }

    private readonly FakeNovaPoshta _np = new();
    private readonly Mock<IAdminService> _admin = new();
    private readonly Mock<IEmailService> _email = new();
    private readonly Mock<INotificationService> _notifications = new();
    private readonly InlineRunner _background = new();

    /// <summary>Runs background work at once and, like the real runner, does not pass failures on.</summary>
    private sealed class InlineRunner : IBackgroundTaskRunner
    {
        public IServiceProvider Services { get; set; } = null!;

        public async Task Run(string name, Func<IServiceProvider, Task> work)
        {
            try { await work(Services); }
            catch (InvalidOperationException) { }
        }
    }
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private WaybillService Create(string settings = $$"""{"apiKey":"k",{{Sender}}}""", string slug = "nova-poshta", long statusId = 1)
    {
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Slug = slug, Settings = settings });
        _db.OrderStatuses.AddRange(
            new OrderStatus { Id = 1, Name = "Прийнято", SortOrder = 1 },
            new OrderStatus { Id = 3, Name = "Відправлено", SortOrder = 3 },
            new OrderStatus { Id = 4, Name = "Доставлено", SortOrder = 4, IsFinal = true });
        _db.Orders.Add(new Order { Id = 7, OrderNumber = "ВП-7", Email = "buyer@example.com", DeliveryMethodId = 1, StatusId = statusId });
        _db.SaveChanges();
        _background.Services = new ServiceCollection()
            .AddSingleton(_email.Object).AddSingleton(_notifications.Object).AddSingleton(_db).BuildServiceProvider();
        var np = new NovaPoshtaService(new HttpClient(_np), _db, new MemoryCache(new MemoryCacheOptions()));
        return new WaybillService(_db, np, _admin.Object, _background, NullLogger<WaybillService>.Instance, Mock.Of<VypusknykPlus.Application.Services.Telegram.ITelegramNotifier>());
    }

    private static CreateWaybillRequest Request(decimal afterpayment = 900) => new()
    {
        LastName = "Тестенко", FirstName = "Оля", Phone = "+380501112233",
        CityRef = Guid.NewGuid(), WarehouseRef = Guid.NewGuid(), City = "Київ", Warehouse = "Відділення №1",
        Weight = 1.5m, Length = 30, Width = 20, Height = 12, Afterpayment = afterpayment, DeclaredValue = 900, Description = "Стрічки",
    };

    [Fact]
    public async Task Create_BuyerPays_MoneyTransfer_AndIsStored()
    {
        var sut = Create();
        var result = await sut.CreateAsync(7, Request());

        Assert.Equal(("20450000000001", 95.5m, 900m), (result.Number, result.DeliveryCost, result.Afterpayment));
        var doc = _np.Calls["InternetDocument.save"];
        string Field(string name) => doc.GetProperty(name).GetString()!;
        Assert.Equal("Recipient", Field("PayerType"));
        Assert.Equal("WarehouseWarehouse", Field("ServiceType"));
        Assert.Equal("1.5", Field("Weight"));
        Assert.Equal(("wh-36", "city-1", "s1", "c1"), (Field("SenderAddress"), Field("CitySender"), Field("Sender"), Field("ContactSender")));
        Assert.Equal(("r1", "rc1", "380501112233"), (Field("Recipient"), Field("ContactRecipient"), Field("RecipientsPhone")));
        var back = doc.GetProperty("BackwardDeliveryData")[0];
        Assert.Equal(("Money", "900", "Recipient"),
            (back.GetProperty("CargoType").GetString(), back.GetProperty("RedeliveryString").GetString(), back.GetProperty("PayerType").GetString()));
        Assert.Equal("Київ", (await _db.Orders.SingleAsync()).Delivery.City);

        await Assert.ThrowsAsync<ArgumentException>(() => sut.CreateAsync(7, Request()));
    }

    [Theory]
    [InlineData(true, null, "Sender")]
    [InlineData(false, null, "Recipient")]
    [InlineData(true, false, "Recipient")]
    [InlineData(false, true, "Sender")]
    public async Task Create_ShopPaysDelivery_AsPromisedInTheOrder_UnlessChanged(bool promised, bool? chosen, string payer)
    {
        var sut = Create();
        (await _db.Orders.SingleAsync()).FreeDelivery = promised;
        await _db.SaveChangesAsync();

        var request = Request();
        request.SenderPays = chosen;
        var result = await sut.CreateAsync(7, request);

        var doc = _np.Calls["InternetDocument.save"];
        Assert.Equal(payer, doc.GetProperty("PayerType").GetString());
        // The fee for the money transfer stays with the buyer
        Assert.Equal("Recipient", doc.GetProperty("BackwardDeliveryData")[0].GetProperty("PayerType").GetString());
        Assert.Equal(payer == "Sender", result.SenderPays);
        Assert.Equal(payer == "Sender", (await _db.OrderWaybills.SingleAsync()).SenderPays);
    }

    [Fact]
    public async Task Create_PaymentControl_Paid_AndParcelLocker()
    {
        var sut = Create($$"""{"apiKey":"k","afterpayment":"control",{{Sender}}}""");
        var request = Request();
        request.Warehouse = "Поштомат №5";
        await sut.CreateAsync(7, request);
        var doc = _np.Calls["InternetDocument.save"];
        Assert.Equal("900", doc.GetProperty("AfterpaymentOnGoodsCost").GetString());
        Assert.False(doc.TryGetProperty("BackwardDeliveryData", out _));
        Assert.Equal("WarehousePostomat", doc.GetProperty("ServiceType").GetString());

        await sut.DeleteAsync(7);
        await sut.CreateAsync(7, Request(afterpayment: 0));
        doc = _np.Calls["InternetDocument.save"];
        Assert.False(doc.TryGetProperty("AfterpaymentOnGoodsCost", out _));
        Assert.False(doc.TryGetProperty("BackwardDeliveryData", out _));
    }

    [Fact]
    public async Task Create_RefusesBadInput_BeforeCallingNovaPoshta()
    {
        var sut = Create();
        foreach (var spoil in new Action<CreateWaybillRequest>[]
                 {
                     r => r.LastName = "Smith", r => r.Phone = "0501112233", r => r.WarehouseRef = Guid.Empty,
                     r => r.Weight = 0, r => r.Height = 0, r => r.Afterpayment = -1, r => r.DeclaredValue = 0, r => r.Description = " ",
                 })
        {
            var request = Request();
            spoil(request);
            await Assert.ThrowsAsync<ArgumentException>(() => sut.CreateAsync(7, request));
        }
        Assert.Empty(_np.Calls);
    }

    [Fact]
    public async Task Create_WithoutKeyOrForOtherCarrier_ExplainsWhy()
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(() => Create($$"""{{{Sender}}}""").CreateAsync(7, Request()));
        Assert.Contains("API-ключ", error.Message);
        Assert.Empty(_np.Calls);
    }

    [Fact]
    public async Task Create_ForUkrposhta_IsRefused() =>
        await Assert.ThrowsAsync<ArgumentException>(() => Create(slug: "ukrposhta").CreateAsync(7, Request()));

    [Theory]
    [InlineData(1, 1, null)]
    [InlineData(5, 1, "Відправлено")]
    [InlineData(5, 3, null)]
    [InlineData(9, 1, "Доставлено")]
    [InlineData(9, 4, null)]
    [InlineData(103, 3, null)]
    public async Task Tracking_MovesOrderOnlyForward(int code, long orderStatus, string? expected)
    {
        var sut = Create(statusId: orderStatus);
        await sut.CreateAsync(7, Request());
        _np.StatusCode = code;
        await sut.RefreshAllAsync();

        Assert.Equal(code, (await _db.OrderWaybills.SingleAsync()).StatusCode);
        _admin.Verify(a => a.UpdateOrderStatusAsync(7, It.IsAny<string>(), "Нова Пошта"), Times.Exactly(expected is null ? 0 : 1));
        if (expected is not null) _admin.Verify(a => a.UpdateOrderStatusAsync(7, expected, "Нова Пошта"));
    }

    [Fact]
    public async Task Tracking_NewWaybillNotFoundYet_StaysCreated_AndFinishedIsSkipped()
    {
        var sut = Create();
        await sut.CreateAsync(7, Request());
        _np.StatusCode = 3;
        Assert.Equal(1, (await sut.RefreshAsync(7)).StatusCode);

        _np.StatusCode = 11;
        await sut.RefreshAllAsync();
        _np.Calls.Clear();
        await sut.RefreshAllAsync();
        Assert.Empty(_np.Calls);
    }

    [Fact]
    public async Task Customer_IsEmailedOnce_WhenParcelIsOnItsWay_AndAgainAfterFailure()
    {
        var sut = Create();
        await sut.CreateAsync(7, Request());
        await sut.RefreshAllAsync();
        _email.Verify(e => e.SendParcelEmailAsync(It.IsAny<string>(), It.IsAny<ParcelEmail>()), Times.Never);

        _np.StatusCode = 5;
        _email.Setup(e => e.SendParcelEmailAsync(It.IsAny<string>(), It.IsAny<ParcelEmail>())).ThrowsAsync(new InvalidOperationException("smtp"));
        await sut.RefreshAllAsync();
        Assert.Null((await _db.OrderWaybills.SingleAsync()).CustomerNotifiedAt);

        _email.Reset();
        await sut.RefreshAllAsync();
        await sut.RefreshAllAsync();
        _email.Verify(e => e.SendParcelEmailAsync("buyer@example.com",
            It.Is<ParcelEmail>(p => p.WaybillNumber == "20450000000001" && p.Afterpayment == 900 && p.OrderNumber == "ВП-7")), Times.Once);
        Assert.NotNull((await sut.RefreshAsync(7)).CustomerNotifiedAt);
    }

    [Fact]
    public async Task Refusal_NotifiesAdminsOnce()
    {
        var sut = Create();
        await sut.CreateAsync(7, Request());
        _np.StatusCode = 7;
        await sut.RefreshAllAsync();
        _notifications.Verify(n => n.OnParcelRefusedAsync(It.IsAny<long>(), It.IsAny<Dictionary<string, string>>()), Times.Never);

        _np.StatusCode = 103;
        await sut.RefreshAsync(7);
        _np.StatusCode = 102;
        await sut.RefreshAsync(7);
        _notifications.Verify(n => n.OnParcelRefusedAsync(7,
            It.Is<Dictionary<string, string>>(c => c["waybillNumber"] == "20450000000001" && c["parcelStatus"] == "статус 103")), Times.Once);
    }

    [Fact]
    public void ParcelEmail_EscapesCustomerText_AndTellsWhatToPay()
    {
        var parcel = new ParcelEmail("<b>Оля</b>", "ВП-7", "204", "Київ", "№1", "28.12.2026", 900);
        var body = EmailService.ParcelBody(parcel);
        Assert.DoesNotContain("<b>Оля", body);
        Assert.Contains("900 грн", body);
        Assert.Contains("а також доставку", body);
        Assert.Contains("лише доставку", EmailService.ParcelBody(parcel with { Afterpayment = 0 }));
        Assert.Contains("нічого платити не потрібно", EmailService.ParcelBody(parcel with { Afterpayment = 0, SenderPays = true }));
        Assert.DoesNotContain("а також доставку", EmailService.ParcelBody(parcel with { SenderPays = true }));
    }

    [Fact]
    public void OrderEmail_TellsHowToPay()
    {
        var order = new OrderEmail("<b>Оля</b>", "ВП-7", 1501, PaymentMethod.Prepay50, "Передоплата 50% на рахунок", true);
        var body = EmailService.OrderBody(order);
        Assert.DoesNotContain("<b>Оля", body);
        Assert.Contains("751 грн", body);
        Assert.Contains("решта 750 грн", body);
        Assert.Contains("безкоштовно", body);
        Assert.Contains("Реквізити надішле менеджер", body);

        var settings = new Dictionary<string, string> { ["payment_iban"] = "UA00 0000", ["payment_recipient"] = "<b>ФОП" };
        body = EmailService.OrderBody(order with { Requisites = PaymentRequisites.From(settings) });
        Assert.Contains("не сплачуйте", body);
        Assert.Contains("Оплата за товар, замовлення ВП-7", body);
        Assert.DoesNotContain("<b>ФОП", body);
        settings["payment_iban"] = "UA213223130000026007233566001";
        Assert.DoesNotContain("не сплачуйте", EmailService.OrderBody(order with { Requisites = PaymentRequisites.From(settings) }));
        Assert.Null(PaymentRequisites.From(new Dictionary<string, string>()));

        body = EmailService.OrderBody(order with { PickupPlace = "вул. <1>", FreeDelivery = false });
        Assert.Contains("Самовивіз: Вінниця, вул. &lt;1&gt;", body);
        Assert.DoesNotContain("накладним", body);
        Assert.DoesNotContain("відправки", body);

        body = EmailService.OrderBody(order with { PaymentSlug = "cod", PaymentName = "Накладний платіж", FreeDelivery = false });
        Assert.DoesNotContain("Реквізити", body);
        Assert.DoesNotContain("безкоштовно", body);
    }

    [Theory]
    [InlineData("money", true, true)]
    [InlineData("money", false, false)]
    [InlineData("control", true, false)]
    public async Task Price_AsksForTransferFeeOnlyWhenBuyerPaysIt(string mode, bool cod, bool expected)
    {
        Create($$"""{"afterpayment":"{{mode}}",{{Sender}}}""");
        var np = new NovaPoshtaService(new HttpClient(_np), _db, new MemoryCache(new MemoryCacheOptions()));
        Assert.Equal(96.5m, (await np.GetPriceAsync(Guid.NewGuid(), 1299.5m, cod ? 649.2m : 0, postomat: false)).Delivery);

        var sent = _np.Calls["InternetDocument.getDocumentPrice"];
        Assert.Equal(("city-1", "1300"), (sent.GetProperty("CitySender").GetString(), sent.GetProperty("Cost").GetString()));
        Assert.Equal(expected, sent.TryGetProperty("RedeliveryCalculate", out var transfer));
        if (expected) Assert.Equal("650", transfer.GetProperty("Amount").GetString());
        await Assert.ThrowsAsync<ArgumentException>(() => np.GetPriceAsync(Guid.NewGuid(), 0, 0, false));
    }

    [Theory]
    [InlineData(" Київ! ", "київ")]
    [InlineData("Кам’янка", "кам'янка")]
    [InlineData("Kиїв", "київ")]
    [InlineData("Киі\u0308в", "київ")]
    [InlineData("«Львів»/", "львів")]
    [InlineData("Івано-Франківськ, обл.", "івано-франківськ, обл.")]
    [InlineData("Kyiv", "")]
    [InlineData("!!!", "")]
    public void CitySearch_IsCleaned(string typed, string expected) => Assert.Equal(expected, NovaPoshtaSearch.City(typed));

    [Fact]
    public async Task Delete_OnlyBeforeParcelIsHandedOver()
    {
        var sut = Create();
        await sut.CreateAsync(7, Request());
        _np.StatusCode = 5;
        await Assert.ThrowsAsync<ArgumentException>(() => sut.DeleteAsync(7));
        Assert.DoesNotContain("InternetDocument.delete", _np.Calls.Keys);

        _np.StatusCode = 1;
        await sut.DeleteAsync(7);
        Assert.Equal("doc-1", _np.Calls["InternetDocument.delete"].GetProperty("DocumentRefs").GetString());
        Assert.Empty(_db.OrderWaybills);
    }

    [Fact]
    public async Task Label_IsPdf_WebPageIsAnError()
    {
        var sut = Create();
        await sut.CreateAsync(7, Request());
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(await sut.GetLabelAsync(7)));
        Assert.Contains("20450000000001", _np.LabelUrl);

        _np.Label = "<html>";
        var error = await Assert.ThrowsAsync<NovaPoshtaException>(() => sut.GetLabelAsync(7));
        Assert.DoesNotContain("apiKey", error.Message);
    }
}
