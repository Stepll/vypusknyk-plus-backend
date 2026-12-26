using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class OrderPaymentTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly OrderPaymentService _sut;
    private readonly Mock<ICustomerNotifier> _notifier = new();
    private readonly Mock<IBackgroundTaskRunner> _background = new();

    public OrderPaymentTests()
    {
        _db.Orders.Add(new Order { Id = 7, OrderNumber = "ВП-7", Total = 1501 });
        _db.SaveChanges();
        _sut = new OrderPaymentService(_db, _background.Object);
        var services = new ServiceCollection().AddSingleton(_notifier.Object).BuildServiceProvider();
        _background.Setup(b => b.Run(It.IsAny<string>(), It.IsAny<Func<IServiceProvider, Task>>()))
            .Returns((string _, Func<IServiceProvider, Task> work) => work(services));
    }

    private Task<OrderPaymentResponse> Add(decimal amount, DateOnly? day = null) =>
        _sut.AddAsync(7, new() { Amount = amount, PaidOn = day ?? Day, Note = " " }, "Адмін");

    [Theory]
    [InlineData("prepay-50", 1501, 751)]
    [InlineData("prepay-100", 1501.5, 1501.5)]
    [InlineData("online", 100, 100)]
    [InlineData("cod", 1501, 0)]
    [InlineData(null, 1501, 0)]
    public void Required_DependsOnMethod(string? slug, decimal total, decimal expected) =>
        Assert.Equal(expected, OrderPayment.Required(slug, total));

    [Fact]
    public async Task Payments_AddUp_ButNotOverTotal()
    {
        var first = await Add(751);
        Assert.Equal(("Адмін", null), (first.AdminName, first.Note));
        await Assert.ThrowsAsync<ArgumentException>(() => Add(750.01m));
        await Add(750);
        await Assert.ThrowsAsync<ArgumentException>(() => Add(1));

        await _sut.DeleteAsync(7, first.Id);
        Assert.Equal(750, await _db.OrderPayments.SumAsync(p => p.Amount));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Buyer_IsToldOnlyWhenAsked(bool notify)
    {
        var payment = await _sut.AddAsync(7, new() { Amount = 10, PaidOn = Day, NotifyCustomer = notify }, "Адмін");
        _notifier.Verify(n => n.PaymentReceivedAsync(7, payment.Id), Times.Exactly(notify ? 1 : 0));
    }

    [Fact]
    public async Task BadInput_IsRefused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Add(0));
        await Assert.ThrowsAsync<ArgumentException>(() => Add(-5));
        await Assert.ThrowsAsync<ArgumentException>(() => Add(5, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3))));
        await Assert.ThrowsAsync<ArgumentException>(() => Add(5, default(DateOnly)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.AddAsync(8, new() { Amount = 1, PaidOn = Day }, ""));

        var payment = await Add(5);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.DeleteAsync(8, payment.Id));
        Assert.Single(_db.OrderPayments);
    }
}
