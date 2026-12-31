using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Account;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.ValueObjects;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class AccountTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly SavedDeliveryService _delivery;

    public AccountTests()
    {
        _delivery = new SavedDeliveryService(_db);
        _db.Users.AddRange(new User { Id = 1, FullName = "Олена", Email = "a@test.com" }, new User { Id = 2, FullName = "Ірина", Email = "b@test.com" });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "НП", Slug = "nova-poshta", IsEnabled = true });
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "50%", Slug = "prepay-50", IsEnabled = true });
        _db.OrderStatuses.Add(new OrderStatus { Id = 1, Name = "Прийнято", SortOrder = 1 });
        _db.Orders.AddRange(Order(1, "Київ", 2), Order(2, "Львів", 1));
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private static Order Order(long id, string city, int daysAgo) => new()
    {
        Id = id, UserId = 1, OrderNumber = $"1000-{id:0000}", StatusId = 1, DeliveryMethodId = 1, PaymentMethodId = 1, CreatedAt = DateTime.UtcNow.AddDays(-daysAgo),
        Delivery = new() { City = city, Warehouse = "№1", WarehouseRef = "ref" }, Recipient = new() { FullName = "Отримувач", Phone = "+380501112233" },
        Items = [new() { Name = "Стрічка", Quantity = 2, Price = 100, NamesData = new() { School = "Ліцей 1", Groups = [new() { ClassName = "11-А", Names = "Марія\nІван" }] } }],
    };

    [Fact]
    public async Task Delivery_IsTheLastOrder_UntilTheBuyerSavesTheirOwn()
    {
        var suggested = (await _delivery.GetAsync(1))!;
        Assert.Equal(("Львів", "ref", "nova-poshta", false), (suggested.Delivery.City, suggested.Delivery.WarehouseRef, suggested.Delivery.Method, suggested.Saved));
        Assert.Null(await _delivery.GetAsync(2));

        await _delivery.SaveAsync(1, new SaveDeliveryRequest
        {
            Recipient = new() { FullName = " Марія ", Phone = "050 111 22 33" },
            Delivery = new() { Method = "ukrposhta", City = "Одеса", Warehouse = "зайве", PostalCode = "65000" },
        });
        _db.ChangeTracker.Clear();
        var saved = (await _delivery.GetAsync(1))!;
        Assert.True(saved.Saved);
        Assert.Equal(new SavedDelivery { FullName = "Марія", Phone = "+380501112233", Method = "ukrposhta", City = "Одеса", PostalCode = "65000" }, saved.Delivery);
        Assert.Null(await _delivery.GetAsync(2));

        await _delivery.RemoveAsync(1);
        Assert.Equal("Львів", (await _delivery.GetAsync(1))!.Delivery.City);
    }

    [Fact]
    public async Task Names_AreShownOnlyToTheOwner_AndNotInLists()
    {
        var orders = new OrderService(_db, new OrderPricingService(_db), Mock.Of<ILogger<OrderService>>(), Mock.Of<IBackgroundTaskRunner>(),
            Mock.Of<IPromotionService>(), Mock.Of<IAppSettingsService>(), Mock.Of<IImageService>());

        var item = Assert.Single((await orders.GetByIdAsync(1, 1))!.Contents!);
        Assert.Equal(("Ліцей 1", "Марія\nІван", 2), (item.NamesData!.School, item.NamesData.Groups[0].Names, item.Qty));
        Assert.Null(await orders.GetByIdAsync(2, 1));
        Assert.All((await orders.GetUserOrdersAsync(1)).Items, o => Assert.Null(o.Contents));
    }
}
