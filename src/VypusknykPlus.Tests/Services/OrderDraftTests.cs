using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.DTOs.Promotions;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class OrderDraftTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IPromotionService> _promotions = new();
    private readonly List<string> _started = [];
    private readonly IBackgroundTaskRunner _background;
    private readonly OrderService _orders;
    private readonly AdminService _admin;

    public OrderDraftTests()
    {
        _promotions.Setup(p => p.CalculateDiscountAsync(It.IsAny<decimal>(), It.IsAny<long?>(), It.IsAny<long?>(), It.IsAny<List<CartItemForDiscount>>()))
            .ReturnsAsync((decimal total, long? _, long? _, List<CartItemForDiscount> _) => new CalculateDiscountResponse { FinalTotal = total });
        var settings = new Mock<IAppSettingsService>();
        settings.Setup(s => s.GetPublicAsync()).ReturnsAsync([]);
        var background = new Mock<IBackgroundTaskRunner>();
        background.Setup(b => b.Run(It.IsAny<string>(), It.IsAny<Func<IServiceProvider, Task>>()))
            .Callback((string name, Func<IServiceProvider, Task> _) => _started.Add(name)).Returns(Task.CompletedTask);
        _background = background.Object;
        _orders = new OrderService(_db, new OrderPricingService(_db), Mock.Of<ILogger<OrderService>>(), _background, _promotions.Object,
            settings.Object, Mock.Of<IImageService>(i => i.StorageUrl == "https://shop.example/storage/"));
        _admin = new AdminService(_db, Mock.Of<IImageService>(), Mock.Of<IEmailService>(), _background);

        _db.Products.Add(new Product { Id = 1, Name = "Медаль", Price = 85, Category = new ProductCategory { Id = 1, Name = "Медалі" } });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "НП", Slug = "nova-poshta", IsEnabled = true });
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "50%", Slug = "prepay-50", IsEnabled = true });
        _db.OrderStatuses.AddRange(
            new OrderStatus { Id = 1, Name = "Прийнято", SortOrder = 1 },
            new OrderStatus { Id = 2, Name = "Виробництво", SortOrder = 2 },
            new OrderStatus { Id = 9, Name = "Чернетка від агента", IsDraft = true });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private Task<OrderResponse> Create(string source) => _orders.CreateAsync(7, new CreateOrderRequest
    {
        Items = [new() { ProductId = 1, Name = "Медаль", Qty = 2, Price = 85 }],
        Delivery = new() { Method = "nova-poshta", City = "Київ", Warehouse = "№1" },
        Recipient = new() { FullName = "Олена", Phone = "+380501112233" }, Payment = "prepay-50", GuestToken = "link", UserPromoCardId = 5,
    }, source);

    private void NoDiscountUsed(Times times) => _promotions.Verify(p => p.RecordUsagesAsync(It.IsAny<long>(), It.IsAny<long?>(),
        It.IsAny<long?>(), It.IsAny<decimal>(), It.IsAny<long?>(), It.IsAny<decimal>()), times);

    [Fact]
    public async Task Draft_StartsNothing_UntilConfirmed_AndIsConfirmedOnce()
    {
        var id = (await Create(OrderSource.Agent)).Id;
        var order = await _db.Orders.Include(o => o.OrderStatus).SingleAsync();
        Assert.True(order.OrderStatus.IsDraft);
        Assert.Equal("agent", order.Source);
        Assert.Null(order.UserId);
        Assert.Empty(_started);
        Assert.Empty(await _db.Users.ToListAsync());
        NoDiscountUsed(Times.Never());
        Assert.Empty((await _orders.GetGuestOrdersAsync("link")).Items);

        await _orders.ConfirmDraftAsync(id);

        Assert.Equal(1, order.StatusId);
        Assert.Equal("agent", order.Source);
        Assert.Equal((await _db.Users.SingleAsync()).Id, order.UserId);
        Assert.Equal(["task check after order", "new order notification", "order confirmation email"], _started);
        NoDiscountUsed(Times.Once());
        Assert.Single((await _orders.GetGuestOrdersAsync("link")).Items);

        await Assert.ThrowsAsync<ArgumentException>(() => _orders.ConfirmDraftAsync(id));
        Assert.Equal(3, _started.Count);
    }

    [Theory]
    [InlineData(OrderSource.Site)]
    [InlineData(OrderSource.Bot)]
    [InlineData(OrderSource.Admin)]
    public async Task OtherOrders_AreAcceptedAtOnce(string source)
    {
        Assert.Equal("Прийнято", (await Create(source)).Status);
        Assert.Contains("new order notification", _started);
        Assert.Equal(source, (await _db.Orders.SingleAsync()).Source);
    }

    [Fact]
    public async Task Draft_CannotBeProducedPaidOrShipped()
    {
        var id = (await Create(OrderSource.Agent)).Id;
        var payments = new OrderPaymentService(_db, _background);
        foreach (var action in new Func<Task>[]
        {
            () => _admin.UpdateOrderStatusAsync(id, "Виробництво"),
            () => _admin.UpdateOrderStatusAsync(id, "Прийнято"),
            () => _admin.SetTrackingNumberAsync(id, "0500000000000"),
            () => payments.AddAsync(id, new AddOrderPaymentRequest { Amount = 10, PaidOn = new DateOnly(2026, 1, 1) }, "А"),
            () => new WarehouseService(_db).AddTransactionAsync(new CreateStockTransactionRequest { OrderId = id, Quantity = 1, Type = "outcome" }),
        })
            Assert.Contains("чернетка", (await Assert.ThrowsAsync<ArgumentException>(action)).Message);
        Assert.Empty(_started);

        await _orders.ConfirmDraftAsync(id);
        await _admin.UpdateOrderStatusAsync(id, "Виробництво");
        await Assert.ThrowsAsync<ArgumentException>(() => _admin.UpdateOrderStatusAsync(id, "Чернетка від агента"));
    }

    [Fact]
    public async Task Draft_IsNotInListsAndStatistics_UnlessAskedFor()
    {
        await Create(OrderSource.Agent);
        await Create(OrderSource.Site);
        async Task<int> Count(string? status, bool unpaid, string? source) => (await _admin.GetOrdersAsync(1, 20, status, unpaid, source)).Total;

        Assert.Equal(1, await Count(null, false, null));
        Assert.Equal(1, await Count(null, true, null));
        Assert.Equal(1, await Count(null, false, "site"));
        Assert.Equal(1, await Count(null, false, "agent"));
        Assert.Equal(0, await Count(null, true, "agent"));
        Assert.Equal(1, await Count("Чернетка від агента", false, null));
        Assert.True((await _admin.GetOrdersAsync(1, 20, null, false, "agent")).Items.Single().IsDraft);

        var board = await _admin.GetOrderBoardAsync();
        Assert.DoesNotContain(board, c => c.Name == "Чернетка від агента");
        Assert.Single(board.SelectMany(c => c.Orders));

        var dashboard = await new DashboardService(_db).GetAsync();
        Assert.Equal(170, dashboard.Revenue.CurrentMonth);
        Assert.Equal(1, dashboard.Orders.NewThisWeek);
        Assert.Single(dashboard.RecentOrders);
        Assert.Equal(["Прийнято", "Виробництво"], dashboard.Orders.StatusCounts.Select(s => s.StatusName));
    }
}
