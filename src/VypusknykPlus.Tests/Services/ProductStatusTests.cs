using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class ProductStatusTests
{
    private readonly AppDbContext _db;
    private readonly AdminService _sut;

    public ProductStatusTests()
    {
        var admin = new Mock<ICurrentAdminProvider>();
        admin.Setup(a => a.GetCurrent()).Returns((1L, "Адмін"));
        var database = Guid.NewGuid().ToString();
        AppDbContext Open(params AuditInterceptor[] audit) =>
            new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(database).AddInterceptors(audit).Options);

        using (var seed = Open())
        {
            seed.ProductCategories.Add(new ProductCategory { Id = 1, Name = "Стрічки" });
            seed.Products.AddRange(Enumerable.Range(1, 5).Select(i => new Product { Id = i, Name = $"Стрічка {i}", CategoryId = 1, Price = 60, IsDeleted = i > 2 }));
            seed.SaveChanges();
        }
        _db = Open(new AuditInterceptor(admin.Object));
        _sut = new AdminService(_db, Mock.Of<IImageService>(), Mock.Of<IEmailService>(), Mock.Of<IBackgroundTaskRunner>());
    }

    private async Task<string> Ids(bool? hidden) =>
        string.Join(' ', (await _sut.GetProductsAsync(1, 20, hidden)).Items.Select(p => p.Id));

    [Fact]
    public async Task ShowsOnlyTheChosenHiddenProducts_AndWritesThemToTheHistory()
    {
        Assert.Equal(2, await _sut.SetProductsStatusAsync([1, 3, 4, 99], false)); // 1 is shown already, 99 does not exist
        Assert.Equal(("1 2 3 4", "5", "1 2 3 4 5"), (await Ids(false), await Ids(true), await Ids(null)));

        var logs = await _db.Set<AuditLog>().OrderBy(l => l.EntityId).ToListAsync();
        Assert.Equal([(3L, "Update"), (4L, "Update")], logs.Select(l => (l.EntityId, l.Action)));
        var change = JsonDocument.Parse(logs[0].ChangesJson!).RootElement.EnumerateArray().Single();
        Assert.Equal(("IsDeleted", "Прихований", "Активний"),
            (change.GetProperty("field").GetString(), change.GetProperty("old").GetString(), change.GetProperty("new").GetString()));
    }

    [Fact]
    public async Task Hides_AndWritesItToTheHistory()
    {
        Assert.Equal(2, await _sut.SetProductsStatusAsync([1, 2, 3], true));
        Assert.Equal(("", 5), (await Ids(false), (await _sut.GetProductsAsync(1, 20, true)).Total));
        Assert.Equal([(1L, "Delete"), (2L, "Delete")], (await _db.Set<AuditLog>().OrderBy(l => l.EntityId).ToListAsync()).Select(l => (l.EntityId, l.Action)));
    }

    [Fact]
    public async Task Removed_AreOutOfTheListUntilAskedFor_AndCanBeReturned()
    {
        await _sut.DeleteProductAsync(1);
        Assert.Equal(1, await _sut.SetProductsStatusAsync([1, 4], true, removed: true)); // 1 is removed already, 4 was hidden
        Assert.Equal(("2 3 5", "2", "3 5"), (await Ids(null), await Ids(false), await Ids(true)));
        Assert.Equal([1, 2, 3, 4, 5], (await _sut.GetProductsAsync(1, 20, withRemoved: true)).Items.Select(p => p.Id));
        Assert.Equal([2], await _db.Products.Select(p => p.Id).ToListAsync()); // what the shop sees

        await _sut.SetProductsStatusAsync([1], false);
        await _sut.SetProductsStatusAsync([4], true);
        Assert.Equal(("1 2", "3 4 5"), (await Ids(false), await Ids(true)));

        var logs = await _db.Set<AuditLog>().OrderBy(l => l.Id).ToListAsync();
        Assert.Equal(["Delete", "Delete", "Update", "Update"], logs.Select(l => l.Action));
        string Change(int i) => string.Join(" → ", new[] { "old", "new" }.Select(k => JsonDocument.Parse(logs[i].ChangesJson!).RootElement[0].GetProperty(k).GetString()));
        Assert.Equal("Видалений → Активний", Change(2));
        Assert.Equal("Видалений → Прихований", Change(3));
    }

    [Fact]
    public async Task SavingTheForm_KeepsTheProductRemoved_UnlessItGetsAnotherStatus()
    {
        await _sut.DeleteProductAsync(1);
        async Task<(bool, bool)> After(bool hidden, bool? removed)
        {
            var saved = await _sut.UpdateProductAsync(1, new SaveProductRequest { Name = "Стрічка 1", Price = 60, CategoryId = 1, IsDeleted = hidden, IsRemoved = removed });
            return (saved.IsDeleted, saved.IsRemoved);
        }
        Assert.Equal((true, true), await After(true, null));
        Assert.Equal((true, false), await After(true, false));
        Assert.Equal((false, false), await After(false, true));
    }

    [Fact]
    public async Task Neighbors_FollowTheFilterOfTheList()
    {
        await _sut.DeleteProductAsync(2);
        Assert.Equal(new(1, 4), await _sut.GetProductNeighborsAsync(3));
        Assert.Equal(new(2, 4), await _sut.GetProductNeighborsAsync(3, withRemoved: true));
        Assert.Equal(new(1, null), await _sut.GetProductNeighborsAsync(3, hidden: false));
        Assert.Equal(new(null, 3), await _sut.GetProductNeighborsAsync(1));
        Assert.Equal(new(null, 5), await _sut.GetProductNeighborsAsync(3, search: "стрічка 5"));
    }

    [Fact]
    public void Request_NeedsProductsAndAStatus()
    {
        var validator = new ProductStatusRequestValidator();
        Assert.True(validator.Validate(new ProductStatusRequest { Ids = [1], IsDeleted = false }).IsValid);
        Assert.False(validator.Validate(new ProductStatusRequest { Ids = [1] }).IsValid);
        Assert.False(validator.Validate(new ProductStatusRequest { IsDeleted = true }).IsValid);
    }
}
