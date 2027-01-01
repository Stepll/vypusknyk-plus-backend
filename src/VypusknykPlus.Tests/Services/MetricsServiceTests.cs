using Microsoft.EntityFrameworkCore;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class MetricsServiceTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly MetricsService _sut;
    private static readonly DateOnly March = new(2027, 3, 1);

    public MetricsServiceTests()
    {
        _sut = new MetricsService(_db, Mock.Of<IBackgroundTaskRunner>());
        _db.PaymentMethods.AddRange(new PaymentMethod { Id = 1, Name = "50%", Slug = "prepay-50" }, new PaymentMethod { Id = 2, Name = "Накладний", Slug = "cod" });
        _db.OrderStatuses.AddRange(new OrderStatus { Id = 1, Name = "Прийнято" }, new OrderStatus { Id = 9, Name = "Чернетка", IsDraft = true });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private void Order(string source, string? channel = null, decimal paid = 0, long status = 1, DateTime? at = null, long payment = 1) => _db.Orders.Add(new Order
    {
        Source = source, Channel = channel, Total = 100, StatusId = status, PaymentMethodId = payment, CreatedAt = at ?? new DateTime(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc),
        Payments = paid > 0 ? [new OrderPayment { Amount = paid }] : [],
    });

    [Fact]
    public async Task Orders_AreCountedBySourceAndChannel_DraftsApart()
    {
        Order("site", "chatgpt", paid: 50);
        Order("site", "chatgpt", paid: 49); // less than the prepayment
        Order("site");
        Order("site", payment: 2); // nothing is needed in advance, but nothing has come either
        Order("agent", status: 9);
        Order("agent");
        Order("agent", paid: 100);
        _db.SaveChanges();

        var m = await _sut.GetAsync(March, new(2027, 3, 31));

        Assert.Equal([("site", 4, 1, 400m), ("agent", 2, 1, 200m)], m.Sources.Select(s => (s.Source, s.Orders, s.Paid, s.Total)));
        Assert.Equal((3, 2, 1), (m.Drafts.Created, m.Drafts.Confirmed, m.Drafts.Paid));
        Assert.Equal([("chatgpt", 0L, 2, 1, 200m)], m.Channels.Select(c => (c.Channel, c.Visits, c.Orders, c.Paid, c.Total)));
    }

    [Fact]
    public async Task Period_IsInKyivDays()
    {
        Order("site", at: new DateTime(2027, 2, 28, 21, 59, 0, DateTimeKind.Utc)); // still February in Kyiv
        Order("site", at: new DateTime(2027, 2, 28, 22, 0, 0, DateTimeKind.Utc));
        Order("site", at: new DateTime(2027, 3, 1, 22, 0, 0, DateTimeKind.Utc)); // already 2 March
        _db.SaveChanges();
        Assert.Equal(1, (await _sut.GetAsync(March, March)).Sources.Single().Orders);
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.GetAsync(March, March.AddDays(-1)));
    }

    [Fact]
    public async Task Counters_AddUp_AndShowOnlyThePeriod()
    {
        var today = KyivTime.Today;
        await _sut.AddAsync(Metric.Visit("google"), 1);
        await _sut.AddAsync(Metric.Visit("google"), 2);
        await _sut.AddAsync(Metric.Tool(false, "create_order_draft", true), 4);
        await _sut.AddAsync(Metric.Tool(false, "create_order_draft", false), 1);
        await _sut.AddAsync(Metric.Tool(true, "orders", true), 5);
        await _sut.AddAsync(Metric.NameProblems, 3);
        await _sut.AddAsync(Metric.Step("product"), 2);
        await _sut.AddAsync(Metric.Step("cart"), 1);
        _db.DailyCounters.Add(new DailyCounter { Day = today.AddDays(-9), Name = Metric.Visit("google"), Count = 100 });
        _db.SaveChanges();

        var m = await _sut.GetAsync(today.AddDays(-1), today);

        Assert.Equal(("google", 3L), m.Channels.Select(c => (c.Channel, c.Visits)).Single());
        Assert.Equal([("create_order_draft", false, 4L, 1L), ("orders", true, 5L, 0L)], m.Tools.Select(t => (t.Tool, t.IsAdmin, t.Done, t.Refused)));
        Assert.Equal(3, m.Names.Problems);
        Assert.Equal([("product", 2L), ("cart", 1L), ("checkout", 0L), ("order", 0L)], m.Steps.Select(s => (s.Step, s.Visits)));
        Assert.Equal(today, m.StepsSince);
        Assert.Equal(today.AddDays(-9), m.CountingSince);
    }

    [Theory]
    [InlineData("chatgpt", "chatgpt")]
    [InlineData("<script>", null)]
    [InlineData(null, null)]
    public void UnknownChannels_AreDropped(string? sent, string? kept) => Assert.Equal(kept, VisitChannel.Known(sent));

    [Fact]
    public void Steps_AreTakenOnce_AndOnlyKnown() => Assert.Equal(["product", "cart"], VisitStep.Known(["cart", "product", "cart", "<script>"]));

    [Theory]
    [InlineData("gclid=Cj0KCQiA_test-1", true)]
    [InlineData("wbraid=Cj0KCQiA_test-1", true)]
    [InlineData("fbclid=Cj0KCQiA_test-1", false)]
    [InlineData("gclid=<script>alert(1)", false)]
    [InlineData("gclid=Cj0KCQiA_test-1\n", false)]
    [InlineData("gclid=", false)]
    [InlineData(null, false)]
    public void OnlyClicksOnGoogleAds_AreKept(string? sent, bool kept) => Assert.Equal(kept ? sent : null, VisitChannel.AdClick(sent));
}
