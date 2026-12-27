using Microsoft.EntityFrameworkCore;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class OrderBoardTests
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly AdminService _sut;

    public OrderBoardTests()
    {
        _db.PaymentMethods.AddRange(
            new PaymentMethod { Id = 1, Name = "50%", Slug = PaymentMethod.Prepay50 },
            new PaymentMethod { Id = 2, Name = "При отриманні", Slug = PaymentMethod.CashOnDelivery });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "Нова Пошта", Slug = "nova-poshta" });
        _db.OrderStatuses.AddRange(
            new OrderStatus { Id = 1, Name = "Прийнято", SortOrder = 1 },
            new OrderStatus { Id = 4, Name = "Доставлено", SortOrder = 4, IsFinal = true },
            new OrderStatus { Id = 6, Name = "Прихований", SortOrder = 6, IsActive = false });
        _db.SaveChanges();
        _sut = new AdminService(_db, Mock.Of<IImageService>(), Mock.Of<IEmailService>(), Mock.Of<IBackgroundTaskRunner>());
    }

    private void Add(string number, int daysAgo, decimal paid = 0, long statusId = 1, long paymentId = 1)
    {
        var date = DateTime.UtcNow.AddDays(-daysAgo);
        _db.Orders.Add(new Order
        {
            OrderNumber = number, StatusId = statusId, DeliveryMethodId = 1, PaymentMethodId = paymentId, Total = 1001,
            CreatedAt = date, UpdatedAt = date, Recipient = new() { FullName = "О", Phone = "1" },
            Items = [new OrderItem { Name = "Стрічка", Quantity = 25 }],
            Payments = paid > 0 ? [new OrderPayment { Amount = paid }] : [],
        });
        _db.SaveChanges();
    }

    [Fact]
    public async Task PaidOrdersComeFirst_ThenOldest()
    {
        Add("unpaid-old", 9);
        Add("cash", 8, paymentId: 2);
        Add("part", 7, paid: 500); // 501 needed
        Add("paid-new", 1, paid: 501);
        Add("paid-old", 3, paid: 1001);

        var column = (await _sut.GetOrderBoardAsync())[0];

        Assert.Equal(["paid-old", "paid-new", "unpaid-old", "cash", "part"], column.Orders.Select(o => o.OrderNumber));
        Assert.Equal(501, column.Orders[0].RequiredPrepayment);
        Assert.Equal(25, column.Orders[0].Items.Single().Quantity);
    }

    [Fact]
    public async Task FinishedOrders_LeaveAfterTwoWeeks_NewestFirst()
    {
        Add("old", 15, statusId: 4);
        Add("recent", 10, statusId: 4);
        Add("newest", 1, statusId: 4);
        Assert.Equal(["newest", "recent"], (await _sut.GetOrderBoardAsync()).Single(c => c.IsFinal).Orders.Select(o => o.OrderNumber));
    }

    [Fact]
    public async Task HiddenStatus_IsShownOnlyWithOrders()
    {
        Assert.DoesNotContain(await _sut.GetOrderBoardAsync(), c => c.Name == "Прихований");
        Add("lost", 1, statusId: 6);
        Assert.Contains(await _sut.GetOrderBoardAsync(), c => c.Name == "Прихований" && c.Orders.Count == 1);
    }
}
