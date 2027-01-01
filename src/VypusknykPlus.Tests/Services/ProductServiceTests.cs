using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Products;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class ProductServiceTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly ProductService _sut;

    public ProductServiceTests()
    {
        // The first subcategory of the real shop has the id 0
        _db.ProductCategories.AddRange(
            new ProductCategory { Id = 1, Name = "Стрічки", Subcategories = [new() { Id = 20, Name = "Інші" }, new() { Id = 7, Name = "Для вчителів" }] },
            new ProductCategory { Id = 2, Name = "Медалі" });
        _db.Products.AddRange(
            new Product { Id = 1, Name = "Стрічка синя", CategoryId = 1, SubcategoryId = 7, Color = "blue", Price = 60 },
            new Product { Id = 2, Name = "Стрічка біла", CategoryId = 1, SubcategoryId = 7, Color = "white", Price = 50, IsNew = true },
            new Product { Id = 3, Name = "Атласна стрічка без напису", CategoryId = 1, SubcategoryId = 20, Color = "white", Price = 20 },
            new Product { Id = 4, Name = "Стрічка на вибір", CategoryId = 1, Price = 70, Popular = true },
            new Product { Id = 5, Name = "Медаль", CategoryId = 2, Price = 90 },
            new Product { Id = 6, Name = "Прихована", CategoryId = 1, SubcategoryId = 7, Color = "blue", Price = 1, IsDeleted = true });
        _db.ProductImages.AddRange(
            new ProductImage { ProductId = 1, ImageKey = "a", CreatedAt = new(2026, 1, 1) },
            new ProductImage { ProductId = 1, ImageKey = "main", CreatedAt = new(2026, 1, 3) },
            new ProductImage { ProductId = 1, ImageKey = "b", CreatedAt = new(2026, 1, 2) });
        _db.SaveChanges();
        _db.Products.Find(1L)!.ImageKey = "main";
        _db.SaveChanges();
        var images = new Mock<IImageService>();
        images.Setup(i => i.GetPublicUrl(It.IsAny<string?>())).Returns((string? key) => key is null ? null : $"/{key}");
        _sut = new(_db, images.Object, NullLogger<ProductService>.Instance);
    }

    public void Dispose() => _db.Dispose();

    private async Task<string> Ids(ProductQueryParams query)
    {
        query.Sort ??= "price-asc";
        return string.Join(' ', (await _sut.GetAllAsync(query)).Items.Select(p => p.Id));
    }

    [Theory]
    [InlineData(null, null, null, false, "3 2 1 4 5")]
    [InlineData("1", null, null, false, "3 2 1 4")]
    [InlineData("2,1", null, null, false, "3 2 1 4 5")]
    [InlineData("1", "7", null, false, "2 1")]
    [InlineData("1,2", "7", null, false, "2 1 5")]
    [InlineData(null, "7,20", null, false, "3 2 1")]
    [InlineData(null, null, "white", false, "3 2")]
    [InlineData(null, "7", "white,blue", true, "2")]
    [InlineData("щось", null, null, false, "3 2 1 4 5")]
    public async Task Filters(string? category, string? subcategory, string? color, bool isNew, string expected) =>
        Assert.Equal(expected, await Ids(new() { Category = category, Subcategory = subcategory, Color = color, IsNew = isNew }));

    [Fact]
    public async Task Pages_AndOnePerCategory()
    {
        var page = await _sut.GetAllAsync(new() { Category = "1", Sort = "price-asc", Page = 2, PageSize = 3 });
        Assert.Equal((4, 4L), (page.Total, page.Items.Single().Id));
        Assert.Null(page.Items[0].Images);
        Assert.Equal("4 5", await Ids(new() { OnePerCategory = true, Sort = "popular" }));
    }

    [Fact]
    public async Task Search_BestFirst_AndFacetsOfWhatIsFound()
    {
        _db.Products.AddRange(
            new Product { Id = 11, Name = "Брошка", CategoryId = 2, Price = 1, Description = "Для завуча" },
            new Product { Id = 12, Name = "Стрічка", CategoryId = 1, Price = 2, Attributes = [new("Напис", "Завуч"), new("Подія", "Останній дзвоник")] },
            new Product { Id = 13, Name = "Стрічка «Завуч» синя", CategoryId = 1, Price = 3, VariantGroup = "z" },
            new Product { Id = 14, Name = "Стрічка «Завучі» біла", CategoryId = 1, Price = 2, VariantGroup = "z", Popular = true },
            new Product { Id = 15, Name = "Дзвоник", CategoryId = 2, Price = 2 });
        await _db.SaveChangesAsync();

        Assert.Equal("13 14 12", await Ids(new() { Search = "завуч", Sort = "popular" }));
        Assert.Equal("12 14 13", await Ids(new() { Search = "завуч", Sort = "price-asc" }));
        Assert.Equal("13 12", await Ids(new() { Search = "завуч", Sort = "popular", OnePerGroup = true }));
        Assert.Equal("15", await Ids(new() { Search = "дзвоник" })); // the event is not what the ribbon looks like
        Assert.Equal("11", await Ids(new() { Search = "брошка завучу" }));
        Assert.Equal("2", await Ids(new() { Search = "біла стрічка", Subcategory = "7" }));
        Assert.Equal("", await Ids(new() { Search = "прихована" }));
        Assert.Equal(await Ids(new()), await Ids(new() { Search = " ! " }));
        Assert.Equal([new ProductFacet(1, null, null, false, 3)], await _sut.GetFacetsAsync("завуч"));
        Assert.Empty(await _sut.GetFacetsAsync("козак"));
    }

    [Fact]
    public async Task Facets_CountWhatIsSold()
    {
        var facets = await _sut.GetFacetsAsync();
        Assert.Equal(5, facets.Sum(f => f.Count));
        Assert.Contains(new ProductFacet(1, 7, "blue", false, 1), facets);
        Assert.Contains(new ProductFacet(1, null, null, false, 1), facets);
    }

    [Fact]
    public async Task OneProduct_HasAllPhotos_MainFirst()
    {
        var ribbon = await _sut.GetByIdAsync(1);
        Assert.Equal(["/main", "/a", "/b"], ribbon!.Images!);
        Assert.Equal((true, false, false), (ribbon.TakesNames, (await _sut.GetByIdAsync(3))!.TakesNames, (await _sut.GetByIdAsync(5))!.TakesNames));
        Assert.Null(await _sut.GetByIdAsync(6));
    }

    [Fact]
    public async Task Related_StartWithTheSameSubcategory()
    {
        Assert.Equal([2L, 3, 4], (await _sut.GetRelatedAsync(1)).Select(p => p.Id));
        Assert.Empty(await _sut.GetRelatedAsync(5));
        Assert.Empty(await _sut.GetRelatedAsync(6));
    }
}
