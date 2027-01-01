using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.DTOs.Promotions;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Assistant;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class ShopAssistantTests : IDisposable
{
    private const string Phone = "+380501112233";
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Dictionary<string, string> _settings = new() { ["free_delivery_threshold"] = "1500", ["ribbon_max_names_per_class"] = "40" };
    private readonly Mock<INovaPoshtaService> _novaPoshta = new();
    private readonly ShopAssistant _sut;

    public ShopAssistantTests()
    {
        var promotions = new Mock<IPromotionService>();
        promotions.Setup(p => p.CalculateDiscountAsync(It.IsAny<decimal>(), It.IsAny<long?>(), It.IsAny<long?>(), It.IsAny<List<CartItemForDiscount>>()))
            .ReturnsAsync((decimal total, long? _, long? _, List<CartItemForDiscount> _) => new CalculateDiscountResponse { FinalTotal = total });
        var settings = Mock.Of<IAppSettingsService>(s => s.GetPublicAsync() == Task.FromResult(_settings));
        var pricing = new OrderPricingService(_db);
        var orders = new OrderService(_db, pricing, Mock.Of<ILogger<OrderService>>(), Mock.Of<IBackgroundTaskRunner>(), promotions.Object, settings,
            Mock.Of<IImageService>(i => i.StorageUrl == "https://shop.example/storage/"));
        _sut = new ShopAssistant(_db, pricing, promotions.Object, settings, orders, _novaPoshta.Object,
            new AttemptLimiter(new MemoryCache(new MemoryCacheOptions())), new CreateOrderRequestValidator(), Options.Create(new EmailSettings { FrontendUrl = "https://shop.example/" }), Mock.Of<IMetricsService>());

        _db.Products.AddRange(
            new Product { Id = 1, Name = "Медаль", Price = 85, MinOrder = 5, Attributes = [new("Матеріал", "Цинковий сплав")], Category = new ProductCategory { Id = 2, Name = "Медалі" } },
            new Product { Id = 2, Name = "Стрічка біла", Price = 60, MinOrder = 1, Category = new ProductCategory { Id = 1, Name = "Стрічки" } });
        _db.RibbonMaterials.AddRange(new RibbonMaterial { Slug = "atlas", Name = "Атлас", SortOrder = 1 }, new RibbonMaterial { Slug = "satin", Name = "Сатин" });
        _db.RibbonColors.AddRange(new RibbonColor { Slug = "blue", Name = "Синій" }, new RibbonColor { Slug = "gold", Name = "Золотий" }, new RibbonColor { Slug = "red", Name = "Червоний", IsActive = false });
        _db.RibbonPrintTypes.AddRange(new RibbonPrintType { Slug = "foil", Name = "Фольга" }, new RibbonPrintType { Slug = "3d", Name = "3Д" });
        _db.RibbonPrintColors.AddRange(new RibbonPrintColor { Slug = "white", Name = "Білий", IsForExtraText = true }, new RibbonPrintColor { Slug = "gold", Name = "Золотий" });
        _db.RibbonFonts.Add(new RibbonFont { Slug = "classic", Name = "Класичний" });
        _db.RibbonEmblems.AddRange(new RibbonEmblem { Slug = "bell", Name = "Дзвіночок", SortOrder = 0 }, new RibbonEmblem { Slug = "star-3d", Name = "Зірка", SortOrder = 5 });
        _db.ConstructorIncompatibilities.AddRange(
            new ConstructorIncompatibility { TypeA = "printType", SlugA = "3d", TypeB = "emblem", Targets = [new() { SlugB = "bell" }] },
            new ConstructorIncompatibility { TypeA = "printType", SlugA = "3d", TypeB = "material", Targets = [new() { SlugB = "satin" }] },
            new ConstructorIncompatibility { TypeA = "color", SlugA = "gold", TypeB = "textColor", IsWarning = true, Message = "погано видно", Targets = [new() { SlugB = "gold" }] });
        _db.ConstructorForcedTexts.Add(new ConstructorForcedText { TriggerType = "printType", TriggerSlug = "3d", TargetField = "mainText", Values = [new() { Value = "Випускник 2027" }] });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "НП", Slug = "nova-poshta", IsEnabled = true });
        _db.PaymentMethods.AddRange(new PaymentMethod { Id = 1, Name = "50%", Slug = "prepay-50", IsEnabled = true }, new PaymentMethod { Id = 2, Name = "Накладний", Slug = "cod", IsEnabled = true });
        _db.OrderStatuses.AddRange(new OrderStatus { Id = 1, Name = "Прийнято" }, new OrderStatus { Id = 9, Name = "Чернетка від агента", IsDraft = true });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static async Task<JsonElement> Read(Task<object> answer) => JsonSerializer.SerializeToElement(await answer, Json);
    private static async Task<string> Refused(Func<Task> action) => (await Assert.ThrowsAsync<ArgumentException>(action)).Message;

    private static AssistantItem Ribbon(AssistantRibbon? ribbon = null, int? qty = null, params string[] names) => new()
    {
        Ribbon = ribbon ?? new() { MainText = "Випускник 2027", Color = "Синій" }, Quantity = qty, School = "Ліцей 42",
        Classes = names.Length > 0 ? [new() { ClassName = "11-A", Names = [.. names] }] : null,
    };

    private Task<JsonElement> Draft(List<AssistantItem> items, string phone = Phone, string payment = "prepay-50") => Read(_sut.CreateDraftAsync(items,
        new() { Method = "nova-poshta", City = "Київ", Branch = "Відділення №1", BranchRef = Guid.NewGuid() }, "Коваль Олена", phone, payment, null, null, "1.2.3.4"));

    [Fact]
    public async Task Pickup_IsOfferedWhenItIsOn_AndNeedsNoAddress()
    {
        string Delivery(JsonElement quote) => quote.GetProperty("delivery").GetString()!;
        Assert.DoesNotContain("Вінниці", Delivery(await Read(_sut.QuoteAsync([Ribbon(qty: 2)]))));
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 3, Name = "Самовивіз у Вінниці", Slug = Pickup.Slug, IsEnabled = true });
        await _db.SaveChangesAsync();
        Assert.Contains("у Вінниці можна забрати самому", Delivery(await Read(_sut.QuoteAsync([Ribbon(qty: 2)]))), StringComparison.OrdinalIgnoreCase);

        await _sut.CreateDraftAsync([Ribbon(qty: 2)], new() { Method = "pickup" }, "Коваль Олена", Phone, "prepay-50", null, null, "1.2.3.4");
        var order = await _db.Orders.SingleAsync();
        Assert.Equal((3, "Вінниця"), (order.DeliveryMethodId, order.Delivery.City));

        _settings[Pickup.PlaceSetting] = "вул. Тестова, 1";
        _db.OrderStatuses.Add(new OrderStatus { Id = 3, Name = "Відправлено" });
        order.StatusId = 3;
        await _db.SaveChangesAsync();
        var status = await Read(_sut.OrderStatusAsync(order.OrderNumber, Phone));
        Assert.Equal(("Готове, можна забирати", "вул. Тестова, 1"), (status.GetProperty("status").GetString(), status.GetProperty("pickup_place").GetString()));
    }

    [Fact]
    public async Task Quote_SaysThatRibbonsAreCountedTogether()
    {
        static int Counted(JsonElement quote) => quote.GetProperty("items")[0].GetProperty("same_fabric_ribbons_in_order").GetInt32();
        Assert.Equal(12, Counted(await Read(_sut.QuoteAsync([Ribbon(qty: 12)]))));
        Assert.Equal(22, Counted(await Read(_sut.QuoteAsync([Ribbon(qty: 12), Ribbon(qty: 10)]))));
    }

    [Fact]
    public async Task Draft_CostsAsQuoted_AndWaitsForTheBuyer()
    {
        List<AssistantItem> items = [Ribbon(null, 3, "Коваль Олена", " Бондар  Іван "), new() { ProductId = 1, Quantity = 5 }];
        var quote = await Read(_sut.QuoteAsync(items));
        var design = quote.GetProperty("items")[0].GetProperty("design");
        Assert.Equal("bell", design.GetProperty("emblem").GetString());
        Assert.Equal("Ліцей 42", design.GetProperty("school").GetString());
        Assert.Equal(["prepay-50"], quote.GetProperty("payment_options").EnumerateArray().Select(p => p.GetProperty("payment").GetString()));

        var draft = await Draft(items);
        Assert.Equal(quote.GetProperty("total_uah").GetDecimal(), draft.GetProperty("total_uah").GetDecimal());

        var order = await _db.Orders.Include(o => o.Items).Include(o => o.OrderStatus).SingleAsync();
        Assert.Equal((true, "agent", $"https://shop.example/draft/{order.GuestToken}"),
            (order.OrderStatus.IsDraft, order.Source, draft.GetProperty("check_and_confirm_url").GetString()));
        var ribbon = order.Items.Single(i => i.ProductId is null);
        Assert.Equal(("11-А", "Коваль Олена\nБондар Іван", 3), (ribbon.NamesData!.Groups.Single().ClassName, ribbon.NamesData.Groups[0].Names, ribbon.Quantity));
        Assert.Equal(("blue", "atlas", "foil", "white", "Ліцей 42"), (ribbon.RibbonCustomization!.Color, ribbon.RibbonCustomization.Material,
            ribbon.RibbonCustomization.PrintType, ribbon.RibbonCustomization.TextColor, ribbon.RibbonCustomization.School));
        Assert.Null(order.Delivery.WarehouseRef); // came without the code of its city
        Assert.Null(order.UserId);
    }

    [Fact]
    public async Task Ribbon_FollowsTheRulesOfTheConstructor()
    {
        Task<string> No(AssistantRibbon r) => Refused(() => _sut.QuoteAsync([Ribbon(r, 1)]));
        Assert.Contains("не поєднується", await No(new() { MainText = "Випускник 2027", PrintType = "3d", Material = "satin" }));
        Assert.Contains("«Випускник 2027»", await No(new() { MainText = "Інше", PrintType = "3d" }));
        Assert.Contains("blue (Синій)", await No(new() { MainText = "А", Color = "red" })); // switched off
        Assert.Contains("main_text", await No(new()));
        Assert.Contains("можна до 30", await No(new() { MainText = new string('а', 31) }));

        // What is not chosen must fit what is: another emblem for 3D
        await Draft([Ribbon(new() { MainText = "Випускник 2027", PrintType = "3d" }, 1)]);
        Assert.Equal(5, (await _db.OrderItems.SingleAsync()).RibbonCustomization!.EmblemKey);

        var notes = (await Read(_sut.QuoteAsync([Ribbon(new() { MainText = "А", Color = "gold", TextColor = "gold" }, 1)]))).GetProperty("notes").ToString();
        Assert.Contains("погано видно", notes);
    }

    [Fact]
    public async Task Mistakes_AreExplained()
    {
        Assert.Contains("мінімальне замовлення 5", await Refused(() => _sut.QuoteAsync([new() { ProductId = 1, Quantity = 1 }])));
        Assert.Contains("лише на стрічках", await Refused(() => _sut.QuoteAsync([new() { ProductId = 1, Classes = [new() { Names = ["А Б"] }] }])));
        Assert.Contains("або product_id, або ribbon", await Refused(() => _sut.QuoteAsync([new() { Quantity = 1 }])));
        Assert.Contains("Товару 77", await Refused(() => _sut.QuoteAsync([new() { ProductId = 77, Quantity = 1 }])));
        Assert.Contains("вкажіть кількість", await Refused(() => _sut.QuoteAsync([new() { ProductId = 2 }])));
        Assert.Contains("не менше", await Refused(() => _sut.QuoteAsync([Ribbon(null, 1, "А Б", "В Г")])));
        Assert.Contains("можна до 40", await Refused(() => _sut.QuoteAsync([Ribbon(null, null, [.. Enumerable.Repeat("А Б", 41)])])));
        Assert.Contains("+380", await Refused(() => Draft([Ribbon(null, 1)], "123")));
        Assert.Contains("оплати", await Refused(() => Draft([Ribbon(null, 1)], payment: "bitcoin")));
        Assert.Contains("передоплати", await Refused(() => Draft([Ribbon(null, null, "А Б")], payment: "cod")));
        _settings["constructor_enabled"] = "false";
        Assert.Contains("Конструктор", await Refused(() => _sut.QuoteAsync([Ribbon(null, 1)])));
        Assert.Empty(_db.Orders);
    }

    [Fact]
    public async Task Status_NeedsBothNumberAndPhone_AndCannotBeGuessed()
    {
        await Draft([Ribbon(null, 1, "Коваль Олена")]);
        var order = await _db.Orders.SingleAsync();
        var draft = await Read(_sut.OrderStatusAsync(order.OrderNumber.ToLower(), "050 111 22 33"));
        Assert.Contains("підтвердження", draft.GetProperty("status").GetString());
        Assert.DoesNotContain(order.GuestToken!, draft.ToString()); // the link is only for who made the draft

        order.StatusId = 1;
        await _db.SaveChangesAsync();
        var answer = (await Read(_sut.OrderStatusAsync(order.OrderNumber, Phone))).ToString();
        Assert.Contains("Прийнято", answer);
        Assert.Contains("1–5 робочих днів", answer);
        Assert.Contains("після оплати", answer);
        foreach (var personal in new[] { "Коваль", "Київ", "501112233" }) Assert.DoesNotContain(personal, answer);

        var wrongPhone = await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.OrderStatusAsync(order.OrderNumber, "+380509999999"));
        var wrongNumber = await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.OrderStatusAsync("0000-0000", Phone));
        Assert.Equal(wrongPhone.Message, wrongNumber.Message);

        for (var n = 0; n < 12; n++) await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.OrderStatusAsync($"1000-00{n:00}", Phone));
        await Assert.ThrowsAsync<TooManyRequestsException>(() => _sut.OrderStatusAsync(order.OrderNumber, Phone));
    }

    [Fact]
    public async Task Drafts_OfOneBuyer_AreLimited()
    {
        for (var n = 0; n < 10; n++) await Draft([Ribbon(null, 1)]);
        await Assert.ThrowsAsync<TooManyRequestsException>(() => Draft([Ribbon(null, 1)]));
        await Draft([Ribbon(null, 1)], "+380671112233");
    }

    [Fact]
    public async Task Catalog_AndOptions_ShowOnlyWhatIsSold()
    {
        var found = await Read(_sut.CatalogAsync("біла стрічка", null));
        var product = found.GetProperty("products").EnumerateArray().Single();
        Assert.Equal((2, "https://shop.example/catalog/2"), (product.GetProperty("product_id").GetInt32(), product.GetProperty("url").GetString()));
        Assert.Equal(2, (await Read(_sut.CatalogAsync(null, null))).GetProperty("found").GetInt32());
        var medal = (await Read(_sut.CatalogAsync("цинковий", null))).GetProperty("products").EnumerateArray().Single();
        Assert.Equal("Цинковий сплав", medal.GetProperty("characteristics").GetProperty("Матеріал").GetString());

        var options = await Read(_sut.RibbonOptionsAsync());
        Assert.Equal(["blue", "gold"], options.GetProperty("colors").EnumerateArray().Select(c => c.GetProperty("slug").GetString()));
        Assert.Equal(["white"], options.GetProperty("extra_text_colors").EnumerateArray().Select(c => c.GetProperty("slug").GetString()));
        Assert.Equal(2, options.GetProperty("forbidden").GetArrayLength());
    }

    [Fact]
    public async Task Catalog_LongList_IsShortened()
    {
        _db.Products.AddRange(Enumerable.Range(100, 60).Select(id => new Product { Id = id, Name = $"Рулон {id} без напису", Description = "Опис", Price = 1, Category = _db.ProductCategories.First() }));
        await _db.SaveChangesAsync();
        var found = await Read(_sut.CatalogAsync("рулон", null));
        Assert.Equal((60, 50), (found.GetProperty("found").GetInt32(), found.GetProperty("products").GetArrayLength()));
        Assert.Contains("Показано 50", found.GetProperty("more").GetString());
        Assert.Equal(JsonValueKind.Null, found.GetProperty("products")[0].GetProperty("description").ValueKind);
        Assert.Equal("Опис", (await Read(_sut.CatalogAsync("рулон 101", null))).GetProperty("products")[0].GetProperty("description").GetString());
    }

    [Fact]
    public async Task DeliveryPoint_TakesTheFirstCity_AndNamesTheOthers()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        _novaPoshta.Setup(n => n.SearchCitiesAsync("Іванівка", default)).ReturnsAsync([new(first.ToString(), "Іванівка 1"), new(second.ToString(), "Іванівка 2")]);
        _novaPoshta.Setup(n => n.SearchCitiesAsync("Нема", default)).ReturnsAsync([]);
        _novaPoshta.Setup(n => n.SearchWarehousesAsync(It.IsAny<Guid>(), "1", default)).ReturnsAsync((Guid id, string _, CancellationToken _) => [new("w", "c", $"№1 {id}")]);

        var answer = await Read(_sut.FindDeliveryPointAsync("Іванівка", null, "1", default));
        Assert.Contains(first.ToString(), answer.GetProperty("branches")[0].GetProperty("name").GetString());
        Assert.Equal(second.ToString(), answer.GetProperty("other_cities")[0].GetProperty("settlement_ref").GetString());
        answer = await Read(_sut.FindDeliveryPointAsync("Іванівка", second, "1", default));
        Assert.Equal("Іванівка 2", answer.GetProperty("city").GetString());
        Assert.Contains("міста немає", await Refused(() => _sut.FindDeliveryPointAsync("Нема", null, null, default)));
    }
}
