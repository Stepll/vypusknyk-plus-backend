using Microsoft.EntityFrameworkCore;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class TrackingNumberTests
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IBackgroundTaskRunner> _background = new();
    private readonly AdminService _sut;

    public TrackingNumberTests()
    {
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "50%", Slug = PaymentMethod.Prepay50 });
        _db.DeliveryMethods.AddRange(new DeliveryMethod { Id = 1, Name = "Нова Пошта", Slug = "nova-poshta" }, new DeliveryMethod { Id = 2, Name = "Укрпошта", Slug = "ukrposhta" });
        _db.OrderStatuses.AddRange(
            new OrderStatus { Id = 1, Name = "Прийнято", SortOrder = 1 },
            new OrderStatus { Id = 3, Name = "Відправлено", SortOrder = 3 },
            new OrderStatus { Id = 4, Name = "Доставлено", SortOrder = 4, IsFinal = true });
        _db.SaveChanges();
        _sut = new AdminService(_db, Mock.Of<IImageService>(), Mock.Of<IEmailService>(), _background.Object);
    }

    private async Task<Order> AddAsync(long statusId, long deliveryId = 2)
    {
        var order = new Order { OrderNumber = "ВП-1", StatusId = statusId, DeliveryMethodId = deliveryId, PaymentMethodId = 1, Recipient = new() { FullName = "О", Phone = "1" } };
        _db.Orders.Add(order);
        await _db.SaveChangesAsync();
        return order;
    }

    private void Emails(string name, int times) =>
        _background.Verify(b => b.Run(name, It.IsAny<Func<IServiceProvider, Task>>()), Times.Exactly(times));

    [Theory]
    [InlineData(1, 3, 1, 0)] // moved to shipped, the status change writes to the buyer
    [InlineData(3, 3, 0, 1)] // already shipped, only the number is new
    [InlineData(4, 4, 0, 0)] // finished, nothing to tell
    public async Task Number_MovesOrderForwardOnly(long from, long to, int byStatus, int byNumber)
    {
        var order = await AddAsync(from);
        await _sut.SetTrackingNumberAsync(order.Id, " 05001 2345 6789 ");

        Assert.Equal("0500123456789", order.TrackingNumber);
        Assert.Equal(to, order.StatusId);
        Emails("order status email", byStatus);
        Emails("tracking number email", byNumber);
    }

    [Fact]
    public async Task Empty_RemovesNumber_Quietly()
    {
        var order = await AddAsync(1);
        order.TrackingNumber = "0500123456789";
        await _sut.SetTrackingNumberAsync(order.Id, " ");
        Assert.Null(order.TrackingNumber);
        Assert.Equal(1, order.StatusId);
        Assert.Empty(_background.Invocations);
    }

    [Theory]
    [InlineData("123", 2)]
    [InlineData("05001234567890", 2)]
    [InlineData("0500123456789", 1)] // Nova Poshta has waybills
    public async Task WrongNumberOrService_IsRefused(string number, long deliveryId)
    {
        var order = await AddAsync(1, deliveryId);
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.SetTrackingNumberAsync(order.Id, number));
        Assert.Null(order.TrackingNumber);
        Assert.Equal(1, order.StatusId);
    }

    [Fact]
    public async Task InternationalFormat_IsAccepted()
    {
        var order = await AddAsync(1);
        await _sut.SetTrackingNumberAsync(order.Id, "rb123456789ua");
        Assert.Equal("RB123456789UA", order.TrackingNumber);
    }
}
