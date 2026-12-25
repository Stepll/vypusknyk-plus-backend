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
    public async Task Product_NamesAddExtraOnlyForNamedItems()
    {
        var p = await Price(new() { ProductId = 1, Qty = 3, NamesData = Names("11-А", "Оля\n\n Іван \n") });
        Assert.Equal(48 * 3 + 20 * 2, p.LineTotal);
    }

    [Fact]
    public async Task DeletedProduct_HasError() =>
        Assert.NotNull((await Price(new() { ProductId = 2, Qty = 1 })).Error);

    [Fact]
    public async Task ItemWithoutProductOrDesign_HasError() =>
        Assert.NotNull((await Price(new() { Name = "Щось", Qty = 1, Price = 1 })).Error);

    [Theory]
    [InlineData("", "foil", 60)]
    [InlineData("Школа 1", "foil", 80)]
    [InlineData("Школа 1", "3d", 100)]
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
        Assert.Equal(35 + 15 + 5, (await Price(new() { Qty = 1, BadgeCustomization = new() { SizeId = 2, TextColorId = 1 } })).BasePrice);
        Assert.Equal(65, (await Price(new() { Qty = 1, BadgeCustomization = new() { SizeId = 2, TextColorId = 1, Names = ["Оля"] } })).BasePrice);
        Assert.Equal(45 + 6, (await Price(new() { Qty = 1, CertificateCustomization = new() { TemplateId = 1, PaperTypeId = 1, FontId = 1 } })).BasePrice);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(48, true)]
    public async Task CreateOrder_RejectsTamperedPrice(int clientPrice, bool accepted)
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
        settings.Setup(s => s.GetPublicAsync()).ReturnsAsync([]);
        var orders = new OrderService(_db, _sut, new Mock<ILogger<OrderService>>().Object,
            new Mock<IBackgroundTaskRunner>().Object, promotions.Object, settings.Object);

        var request = new CreateOrderRequest
        {
            Items = [new() { ProductId = 1, Name = "Стрічка", Qty = 2, Price = clientPrice }],
            Delivery = new() { Method = "nova-poshta" },
            Recipient = new() { FullName = "Тест", Phone = "+380000000000" },
            Payment = "cod",
        };

        if (accepted)
        {
            Assert.Equal(96, (await orders.CreateAsync(7, request)).Total);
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
                new Mock<IBackgroundTaskRunner>().Object, promotions.Object, settings.Object).CreateAsync(null, new CreateOrderRequest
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
        Assert.Single(check.DeliveryMethods);
        Assert.Equal(1, await check.AuditLogs.CountAsync(l => l.EntityType == nameof(Order)));
    }
}
