using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.DTOs.Promotions;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.ValueObjects;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class OrderPricingTests : IDisposable
{
    private static readonly IImageService Images = Mock.Of<IImageService>(i => i.StorageUrl == "https://shop.example/storage/");
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly OrderPricingService _sut;

    public OrderPricingTests()
    {
        var category = new ProductCategory { Id = 1, Name = "Стрічки" };
        _db.Products.AddRange(
            new Product { Id = 1, Name = "Стрічка", Price = 48, Category = category },
            new Product { Id = 2, Name = "Видалена", Price = 10, Category = category, IsDeleted = true });
        _db.RibbonMaterials.Add(new RibbonMaterial { Id = 1, Slug = "atlas", PriceModifier = 0 });
        _db.RibbonMaterials.Add(new RibbonMaterial { Id = 2, Slug = "satin", PriceModifier = 0 });
        _db.RibbonColors.Add(new RibbonColor { Id = 2, Slug = "red", PriceModifier = 0 });
        _db.RibbonColors.Add(new RibbonColor { Id = 1, Slug = "blue-yellow", PriceModifier = 10 });
        _db.BadgeSizes.Add(new BadgeSize { Id = 2, Name = "37 мм", PriceModifier = 15 });
        _db.BadgeTextColors.Add(new BadgeTextColor { Id = 1, Name = "Золотий", PriceModifier = 5 });
        _db.CertificateTemplates.Add(new CertificateTemplate { Id = 1, PriceModifier = 3 });
        _db.CertificatePaperTypes.Add(new CertificatePaperType { Id = 1, PriceModifier = 2 });
        _db.CertificateFonts.Add(new CertificateFont { Id = 1, PriceModifier = 1 });
        _db.SaveChanges();
        _sut = new OrderPricingService(_db);
    }

    public void Dispose() => _db.Dispose();

    private static NamesData Names(string className, string names) =>
        new() { Groups = [new ClassGroup { ClassName = className, Names = names }] };

    private async Task<PricedItem> Price(CreateOrderItemRequest item) => (await _sut.PriceAsync([item])).Single();

    [Fact]
    public async Task Product_UsesDatabasePrice_NotClientPrice()
    {
        var p = await Price(new() { ProductId = 1, Qty = 3, Price = 0.01m });
        Assert.Equal(48, p.BasePrice);
        Assert.Equal(144, p.LineTotal);
    }

    [Fact]
    public async Task Ribbon_NamedOnesHaveTheirOwnPrice()
    {
        var p = await Price(new() { ProductId = 1, Qty = 3, NamesData = Names("11-А", "Оля\n\n Іван \n") });
        Assert.Equal(48 + 100 * 2, p.LineTotal);
        Assert.Equal([new(1, 48, 100), new(20, 48, 80)], p.Tiers!);
    }

    [Theory]
    [InlineData("Стрічка біла", 60, 1, 60, 100, 20, 60, 80)]
    [InlineData("Стрічка біла", 85, 1, 85, 100, 20, 85, 85)]
    [InlineData("Стрічка біла", 100, 1, 100, 100, 20, 80, 80)]
    [InlineData("Стрічка біла", 160, 1, 160, 160, 1, 160, 160)]
    [InlineData("Стрічка біла САТИНОВА", 145, 1, 145, 175, 10, 145, 145)]
    [InlineData("Стрічка біла сатинова", 175, 1, 175, 175, 10, 125, 125)]
    [InlineData("Стрічка біла сатинова", 195, 1, 195, 195, 1, 195, 195)]
    public void ReadyRibbon_IsNeverCheaperThanItsPrice(string name, int price, int from, int plain, int named, int lastFrom, int lastPlain, int lastNamed)
    {
        var tiers = new RibbonPrices(new Dictionary<string, string>()).Ready(name, price);
        Assert.Equal((new PriceTier(from, plain, named), new PriceTier(lastFrom, lastPlain, lastNamed)), (tiers[0], tiers[^1]));
    }

    [Fact]
    public async Task BlankRibbon_HasOnePrice_AndTakesNoNames()
    {
        _db.Products.AddRange(
            new Product { Id = 3, Name = "Атласна стрічка без напису в рулоні", Price = 1000, CategoryId = 1 },
            new Product { Id = 4, Name = "Ткана стрічка на метраж", Price = 10, CategoryId = 1, Attributes = [new("Вид виробу", "Стрічка без напису")] });
        await _db.SaveChangesAsync();
        var roll = await Price(new() { ProductId = 3, Qty = 2 });
        Assert.Equal((2000, null), (roll.LineTotal, roll.Tiers));
        Assert.Equal(300, (await Price(new() { ProductId = 4, Qty = 30 })).LineTotal);
        Assert.Contains("імена не друкуємо", (await Price(new() { ProductId = 4, Qty = 30, NamesData = Names("11-А", "Оля") })).Error);
    }

    [Theory]
    [InlineData("atlas", 0, 19, 60 * 19)]
    [InlineData("atlas", 19, 19, 100 * 19)]
    [InlineData("atlas", 20, 20, 80 * 20)]
    [InlineData("satin", 0, 19, 90 * 19)]
    [InlineData("satin", 0, 20, 70 * 20)]
    [InlineData("satin", 9, 9, 175 * 9)]
    [InlineData("satin", 10, 10, 125 * 10)]
    [InlineData("satin", 5, 20, 125 * 5 + 70 * 15)]
    public async Task DesignedRibbon_PriceDependsOnMaterialNamesAndQuantity(string material, int named, int qty, int expected)
    {
        var names = named == 0 ? null : Names("", string.Join('\n', Enumerable.Repeat("Оля", named)));
        var p = await Price(new() { Qty = qty, NamesData = names, RibbonCustomization = new() { Material = material, Color = "red", PrintType = "foil" } });
        Assert.Equal(expected, p.LineTotal);
    }

    private static CreateOrderItemRequest Designed(string material, int named, int qty, string text = "Випускник") => new()
    {
        Qty = qty, NamesData = named == 0 ? null : Names("", string.Join('\n', Enumerable.Repeat("Оля", named))),
        RibbonCustomization = new() { MainText = text, Material = material, Color = "red", PrintType = "foil" },
    };

    private async Task Costs(int[] expected, params CreateOrderItemRequest[] items) =>
        Assert.Equal(expected, (await _sut.PriceAsync(items)).Select(p => (int)p.LineTotal));

    [Fact]
    public async Task RibbonsOfOneFabric_AreCountedTogether()
    {
        _db.Products.Add(new Product { Id = 5, Name = "Стрічка сатинова", Price = 145, CategoryId = 1 });
        _db.RibbonMaterials.Add(new RibbonMaterial { Id = 3, Slug = "silk" });
        await _db.SaveChangesAsync();

        // Girls and boys of one class, with different inscriptions
        await Costs([80 * 12, 80 * 10], Designed("atlas", 12, 12, "Випускниця"), Designed("atlas", 10, 10));
        await Costs([100 * 12, 100 * 7], Designed("atlas", 12, 12, "Випускниця"), Designed("atlas", 7, 7));
        // One without a name counts too, a ready one and a designed one are the same fabric
        await Costs([80 * 12, 48 * 8], Designed("atlas", 12, 12), new() { ProductId = 1, Qty = 8 });
        // Named satin is cheaper from 10
        await Costs([125 * 6, 145 * 4], Designed("satin", 6, 6), new() { ProductId = 5, Qty = 4 });
        // Different fabrics do not add up
        await Costs([100 * 12, 175 * 9, 100 * 8], Designed("atlas", 12, 12), Designed("satin", 9, 9), Designed("silk", 8, 8));
    }

    [Fact]
    public async Task OnlyRibbonsThatCanBeOrdered_AreCounted()
    {
        _db.Products.AddRange(
            new Product { Id = 6, Name = "Атласна стрічка без напису", Price = 10, CategoryId = 1 },
            new Product { Id = 7, Name = "Стрічка біла", Price = 60, CategoryId = 1, Availability = ProductAvailability.OutOfStock });
        await _db.SaveChangesAsync();
        var priced = await _sut.PriceAsync([Designed("atlas", 12, 12), new() { ProductId = 6, Qty = 30 }, new() { ProductId = 7, Qty = 30 },
            new() { ProductId = 2, Qty = 30 }, new() { Qty = 30, BadgeCustomization = new() { SizeId = 2, TextColorId = 1 } }]);
        Assert.Equal((1200, 12), (priced[0].LineTotal, priced[0].Counted));
        Assert.Equal([0, 0, 0, 0], priced.Skip(1).Select(p => p.Counted));
    }

    [Theory]
    [InlineData("Стрічка «Випускник» біла САТИНОВА", "satin")]
    [InlineData("Стрічка біла шовкова", "silk")]
    [InlineData("Стрічка біла атласна", "atlas")]
    [InlineData("Стрічка з вишивкою", "atlas")]
    public void Fabric_IsReadFromTheName(string name, string fabric) => Assert.Equal(fabric, RibbonPrices.Fabric(name));

    [Fact]
    public async Task RibbonPrices_ComeFromSettings_AndNamesNeverMakeItCheaper()
    {
        _db.AppSettings.AddRange(new AppSetting { Key = "price_ribbon", Value = "95" }, new AppSetting { Key = "price_ribbon_named_bulk_from", Value = "" });
        await _db.SaveChangesAsync();
        var p = await Price(new() { Qty = 1, RibbonCustomization = new() { Material = "atlas", Color = "red", PrintType = "foil" } });
        Assert.Equal([new(1, 95, 100), new(20, 80, 80)], p.Tiers!);
    }

    [Fact]
    public void HasNames_SeesNamesOnAnyProduct()
    {
        Assert.False(OrderPricingService.HasNames(new() { NamesData = Names("11-А", " \n") }));
        Assert.True(OrderPricingService.HasNames(new() { NamesData = Names("", "Оля") }));
        Assert.True(OrderPricingService.HasNames(new() { BadgeCustomization = new() { Names = ["Оля"] } }));
        Assert.True(OrderPricingService.HasNames(new() { CertificateCustomization = new() { NamesCount = 1 } }));
    }

    [Fact]
    public async Task DeletedProduct_HasError() =>
        Assert.NotNull((await Price(new() { ProductId = 2, Qty = 1 })).Error);

    [Fact]
    public async Task ItemWithoutProductOrDesign_HasError() =>
        Assert.NotNull((await Price(new() { Name = "Щось", Qty = 1, Price = 1 })).Error);

    [Theory]
    [InlineData("", "foil", 70)]
    [InlineData("Школа 1", "foil", 90)]
    [InlineData("Школа 1", "3d", 95)]
    public async Task Ribbon_AddsModifiers(string school, string printType, int expected)
    {
        var p = await Price(new()
        {
            Qty = 1,
            RibbonCustomization = new() { Material = "atlas", Color = "blue-yellow", School = school, PrintType = printType }
        });
        Assert.Equal(expected, p.BasePrice);
    }

    [Fact]
    public async Task Ribbon_UnknownOption_HasError() =>
        Assert.NotNull((await Price(new() { Qty = 1, RibbonCustomization = new() { Material = "gold", Color = "blue-yellow" } })).Error);

    [Fact]
    public async Task Badge_And_Certificate_AddModifiers()
    {
        Assert.Equal(25 + 15 + 5, (await Price(new() { Qty = 1, BadgeCustomization = new() { SizeId = 2, TextColorId = 1 } })).BasePrice);
        Assert.Equal(55, (await Price(new() { Qty = 1, BadgeCustomization = new() { SizeId = 2, TextColorId = 1, Names = ["Оля"] } })).BasePrice);
        Assert.Equal(45 + 6, (await Price(new() { Qty = 1, CertificateCustomization = new() { TemplateId = 1, PaperTypeId = 1, FontId = 1 } })).BasePrice);
    }

    [Theory]
    [InlineData(1, false, "96", false)]
    [InlineData(48, true, "96", true)]
    [InlineData(48, true, "97", false)]
    [InlineData(48, true, "0", false)]
    public async Task CreateOrder_RejectsTamperedPrice_AndPromisesFreeDelivery(int clientPrice, bool accepted, string freeFrom, bool free)
    {
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "НП", Slug = "nova-poshta", IsEnabled = true });
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "Накладний", Slug = "cod", IsEnabled = true });
        _db.OrderStatuses.Add(new OrderStatus { Id = 1, Name = "Прийнято" });
        _db.Users.Add(new User { Id = 7, FullName = "Тест" });
        await _db.SaveChangesAsync();

        var promotions = new Mock<IPromotionService>();
        promotions.Setup(p => p.CalculateDiscountAsync(It.IsAny<decimal>(), It.IsAny<long?>(), It.IsAny<long?>(), It.IsAny<List<CartItemForDiscount>>()))
            .ReturnsAsync((decimal total, long? _, long? _, List<CartItemForDiscount> _) => new CalculateDiscountResponse { FinalTotal = total });
        var settings = new Mock<IAppSettingsService>();
        settings.Setup(s => s.GetPublicAsync()).ReturnsAsync(new Dictionary<string, string> { ["free_delivery_threshold"] = freeFrom });
        var orders = new OrderService(_db, _sut, new Mock<ILogger<OrderService>>().Object,
            new Mock<IBackgroundTaskRunner>().Object, promotions.Object, settings.Object, Images);

        var request = new CreateOrderRequest
        {
            Items = [new() { ProductId = 1, Name = "Стрічка", Qty = 2, Price = clientPrice }],
            Delivery = new() { Method = "nova-poshta" },
            Recipient = new() { FullName = "Тест", Phone = "+380000000000" },
            Payment = "cod",
        };

        if (accepted)
        {
            request.Items[0].NamesData = Names("", "Оля");
            Assert.Contains("передоплати", (await Assert.ThrowsAsync<ArgumentException>(() => orders.CreateAsync(7, request))).Message);
            request.Items[0].NamesData = null;

            var order = await orders.CreateAsync(7, request);
            Assert.Equal((96, free, "Накладний"), (order.Total, order.FreeDelivery, order.PaymentName));
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>(() => orders.CreateAsync(7, request));
            Assert.Empty(_db.Orders);
        }
    }

    [Fact]
    public async Task CreateOrder_ForNewGuest_WorksWithAuditLog()
    {
        var database = Guid.NewGuid().ToString();
        AppDbContext Open()
        {
            var admin = new Mock<ICurrentAdminProvider>();
            admin.Setup(a => a.GetCurrent()).Returns((null, "Система"));
            return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(database).AddInterceptors(new AuditInterceptor(admin.Object)).Options);
        }

        using (var seed = Open())
        {
            seed.Products.Add(new Product { Id = 1, Name = "Стрічка", Price = 48, Category = new ProductCategory { Id = 1, Name = "Стрічки" } });
            seed.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "НП", Slug = "nova-poshta", IsEnabled = true });
            seed.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "Накладний", Slug = "cod", IsEnabled = true });
            seed.OrderStatuses.Add(new OrderStatus { Id = 1, Name = "Прийнято" });
            await seed.SaveChangesAsync();
        }

        var warehouse = Guid.NewGuid();
        using (var db = Open())
        {
            var promotions = new Mock<IPromotionService>();
            promotions.Setup(p => p.CalculateDiscountAsync(It.IsAny<decimal>(), It.IsAny<long?>(), It.IsAny<long?>(), It.IsAny<List<CartItemForDiscount>>()))
                .ReturnsAsync((decimal total, long? _, long? _, List<CartItemForDiscount> _) => new CalculateDiscountResponse { FinalTotal = total });
            var settings = new Mock<IAppSettingsService>();
            settings.Setup(s => s.GetPublicAsync()).ReturnsAsync([]);
            await new OrderService(db, new OrderPricingService(db), new Mock<ILogger<OrderService>>().Object,
                new Mock<IBackgroundTaskRunner>().Object, promotions.Object, settings.Object, Images).CreateAsync(null, new CreateOrderRequest
            {
                Items = [new() { ProductId = 1, Name = "Стрічка", Qty = 2, Price = 48 }],
                Delivery = new() { Method = "nova-poshta", City = "Київ", Warehouse = "№1", CityRef = Guid.NewGuid(), WarehouseRef = warehouse },
                Recipient = new() { FullName = "Гість", Phone = "+380501112233" },
                Payment = "cod",
                GuestToken = "guest",
            });
        }

        using var check = Open();
        Assert.Equal(warehouse.ToString(), (await check.Orders.SingleAsync()).Delivery.WarehouseRef);
        Assert.Equal(1, await check.AuditLogs.CountAsync(l => l.EntityType == nameof(Order)));

        // The buyer sees the order on the same device and keeps it after signing in
        var orders = new OrderService(check, new OrderPricingService(check), new Mock<ILogger<OrderService>>().Object,
            new Mock<IBackgroundTaskRunner>().Object, new Mock<IPromotionService>().Object, new Mock<IAppSettingsService>().Object, Images);
        Assert.Equal("Прийнято", Assert.Single((await orders.GetGuestOrdersAsync("guest")).Items).Status);
        Assert.Empty((await orders.GetGuestOrdersAsync("other")).Items);
        check.Users.Add(new User { Id = 50, FullName = "Покупець", Email = "b@example.com" });
        await check.SaveChangesAsync();
        await orders.ClaimGuestOrdersAsync(50, null);
        Assert.NotEqual(50, (await check.Orders.SingleAsync()).UserId);
        await orders.ClaimGuestOrdersAsync(50, "guest");
        Assert.Equal(50, (await check.Orders.SingleAsync()).UserId);

        Assert.Single(check.DeliveryMethods);
    }
}
