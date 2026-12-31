using Microsoft.EntityFrameworkCore;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class ProductPriceTests
{
    private readonly AppDbContext _db;
    private readonly ProductPriceService _sut;

    public ProductPriceTests()
    {
        var admin = new Mock<ICurrentAdminProvider>();
        admin.Setup(a => a.GetCurrent()).Returns((1L, "Адмін"));
        var database = Guid.NewGuid().ToString();
        AppDbContext Open(params AuditInterceptor[] audit) =>
            new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(database).AddInterceptors(audit).Options);

        using (var seed = Open())
        {
            seed.ProductCategories.AddRange(new ProductCategory { Id = 1, Name = "Стрічки" }, new ProductCategory { Id = 2, Name = "Медалі" });
            seed.AppSettings.Add(new AppSetting { Key = "price_ribbon_named", Value = "110" });
            seed.Products.AddRange(
                new Product { Id = 1, Name = "Стрічка атласна", CategoryId = 1, Price = 90, Attributes = [new("Матеріал", "Атлас")] },
                new Product { Id = 2, Name = "Стрічка сатинова", CategoryId = 1, Price = 95.5m, IsDeleted = true },
                new Product { Id = 3, Name = "Стрічка без напису", CategoryId = 1, Price = 40 },
                new Product { Id = 4, Name = "Медаль", CategoryId = 2, Price = 85 },
                new Product { Id = 5, Name = "Видалена", CategoryId = 2, Price = 10, IsDeleted = true, IsRemoved = true });
            seed.SaveChanges();
        }
        _db = Open(new AuditInterceptor(admin.Object));
        _sut = new ProductPriceService(_db, Mock.Of<IImageService>());
    }

    private async Task<string> Prices() =>
        string.Join(' ', (await _db.Products.IgnoreQueryFilters().AsNoTracking().OrderBy(p => p.Id).ToListAsync()).Select(p => (int)(p.Price * 10)));

    [Fact]
    public async Task ListHasHiddenProductsButNotRemoved_AndTheCommonPriceWithAName()
    {
        var list = await _sut.GetAsync();
        Assert.Equal([1, 2, 3, 4], list.Select(p => p.Id));
        Assert.Equal([110, 175, null, null], list.Select(p => p.NamedPrice));
        Assert.Equal(("Стрічки", "Атлас", true), (list[0].CategoryName, list[0].Attributes.Single().Value, list[1].IsDeleted));
    }

    [Fact]
    public async Task Saves_ButSkipsProductsThatChangedInTheMeantimeOrAreGone()
    {
        var saved = await _sut.SaveAsync([new(1, 90, 99.99m), new(2, 95.5m, 100), new(3, 41, 50), new(4, 85, 85), new(5, 10, 20), new(99, 1, 2)]);
        Assert.Equal(2, saved.Changed);
        Assert.Equal([3, 5, 99], saved.Skipped);
        Assert.Equal("999 1000 400 850 100", await Prices());
    }

    [Fact]
    public async Task ChangesMadeTogether_CanBeFoundAndReturned()
    {
        await _sut.SaveAsync([new(1, 90, 100), new(2, 95.5m, 105.25m)]);
        await _sut.SaveAsync([new(3, 40, 45)]); // one price is not a mass change
        await _sut.SaveAsync([new(1, 100, 120), new(3, 45, 50), new(4, 85, 95)]);

        var batches = await _sut.GetBatchesAsync();
        Assert.Equal([3, 2], batches.Select(b => b.Items.Count));
        Assert.Equal([new(1, 100, 120), new(3, 45, 50), new(4, 85, 95)], batches[0].Items);
        Assert.Equal([new(1, 90, 100), new(2, 95.5m, 105.25m)], batches[1].Items);
        Assert.Equal("Адмін", batches[0].AdminName);

        await _sut.SaveAsync(batches[0].Items.ConvertAll(i => new ProductPriceChange(i.Id, i.Price, i.Was)));
        Assert.Equal("1000 1052 450 850 100", await Prices());
    }

    [Fact]
    public async Task OtherFieldsWithPriceInTheirName_AreNotTakenForAPrice()
    {
        foreach (var p in await _db.Products.ToListAsync()) p.Description = "\"field\":\"Price\"";
        await _db.SaveChangesAsync();
        Assert.Empty(await _sut.GetBatchesAsync());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(-5, false)]
    [InlineData(0.01, true)]
    [InlineData(10.555, false)]
    [InlineData(999_999.99, true)]
    [InlineData(1_000_000, false)]
    public void Price_MustBeOneThatAProductMayHave(double price, bool valid) =>
        Assert.Equal(valid, new ProductPricesRequestValidator().Validate(new ProductPricesRequest { Items = [new(1, 90, (decimal)price)] }).IsValid);

    [Fact]
    public void Request_NeedsEachProductOnce()
    {
        var validator = new ProductPricesRequestValidator();
        Assert.False(validator.Validate(new ProductPricesRequest()).IsValid);
        Assert.False(validator.Validate(new ProductPricesRequest { Items = [new(1, 90, 95), new(1, 90, 96)] }).IsValid);
    }
}
