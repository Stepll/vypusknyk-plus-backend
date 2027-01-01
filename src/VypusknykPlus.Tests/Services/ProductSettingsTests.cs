using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.DTOs.Products;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

/// <summary>Availability, variants, the shop's own code, weight and size</summary>
public class ProductSettingsTests
{
    private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    public ProductSettingsTests()
    {
        using var db = Db();
        db.ProductCategories.Add(new ProductCategory { Id = 1, Name = "Стрічки" });
        db.Products.AddRange(
            Ribbon(1, "Випускник", "Синій"), Ribbon(2, "Випускниця", "Синій"), Ribbon(3, "Випускник", "Білий"),
            Ribbon(4, "Вчитель", "Синій"), Ribbon(5, "Вчитель", "Білий"));
        db.SaveChanges();
    }

    private static Product Ribbon(long id, string text, string color) => new()
    {
        Id = id, Name = $"Стрічка {id}", CategoryId = 1, Price = 60,
        Attributes = [new("Матеріал", "Атлас"), new("Напис", text), new("Колір", color), new("Для кого", text)],
    };

    private AppDbContext Db() => new(_options);
    private AdminService Admin() => new(Db(), Mock.Of<IImageService>(), Mock.Of<IEmailService>(), Mock.Of<IBackgroundTaskRunner>());
    private ProductService Shop() => new(Db(), Mock.Of<IImageService>(), NullLogger<ProductService>.Instance);

    private Task<AdminProductDetailResponse> Variants(long id, params long[] others) => Admin().SetProductVariantsAsync(id, new() { ProductIds = [.. others] });

    private string Groups()
    {
        using var db = Db();
        return string.Join(' ', db.Products.IgnoreQueryFilters().OrderBy(p => p.Id).AsEnumerable().Select(p => p.VariantGroup?.Replace("Група ", "") ?? "-"));
    }

    private void Change(long id, Action<Product> change)
    {
        using var db = Db();
        change(db.Products.IgnoreQueryFilters().Single(p => p.Id == id));
        db.SaveChanges();
    }

    private static SaveProductRequest Request() => new() { Name = "Стрічка", Price = 60, CategoryId = 1 };

    private async Task<ProductImportRow> Import(string[] headers, params object?[] cells) =>
        (await new ProductSheetService(Db(), Mock.Of<IImageService>()).ImportAsync(new()
        {
            Sheets = [new("Стрічки", [[.. headers.Select(h => JsonSerializer.SerializeToElement(h))], [.. cells.Select(c => JsonSerializer.SerializeToElement(c))]])],
        }, true)).Rows[0];

    [Fact]
    public async Task Variants_ShowOnlyWhatDiffers()
    {
        Assert.Null((await Shop().GetByIdAsync(1))!.Variants);
        await Variants(1, 2, 3);

        var variants = (await Shop().GetByIdAsync(3))!.Variants!;
        Assert.Equal([1, 2, 3], variants.Select(v => v.Id));
        Assert.Equal(new() { ["Напис"] = "Випускниця", ["Колір"] = "Синій" }, variants[1].Values);

        // They have their own choice on the page
        Assert.Equal([4, 5], (await Shop().GetRelatedAsync(1)).Select(p => p.Id).Order());
    }

    [Fact]
    public async Task VariantWithoutAValue_CanStillBeChosen()
    {
        Change(1, p => p.Attributes = [.. p.Attributes, new("Особливості", "Стрази")]);
        await Variants(1, 3);
        var variants = (await Shop().GetByIdAsync(1))!.Variants!;
        Assert.Equal(["Колір=Синій, Особливості=Стрази", "Колір=Білий, Особливості=Не вказано"], variants.Select(v => string.Join(", ", v.Values.Select(x => $"{x.Key}={x.Value}"))));
    }

    [Theory]
    [InlineData("", "1 4 5")]
    [InlineData("popular", "1 4 5")]
    [InlineData("price-asc", "3 4 5")]
    [InlineData("price-desc", "3 4 5")]
    public async Task Catalog_ShowsOneVariantOfAGroup(string sort, string expected)
    {
        await Variants(1, 2, 3);
        Change(2, p => (p.Price, p.Color) = (70, "blue"));
        Change(3, p => (p.Price, p.Color) = (50, "white"));

        var list = await Shop().GetAllAsync(new() { OnePerGroup = true, Sort = sort });
        Assert.Equal((expected, 3), (Sorted(list), list.Total));
        var shown = list.Items.Single(p => p.VariantCount is not null);
        Assert.Equal((3, "blue white", 50), (shown.VariantCount, string.Join(' ', shown.VariantColors!), shown.VariantPriceFrom));

        // The site map and the text for AI need every page
        Assert.Equal("1 2 3 4 5", Sorted(await Shop().GetAllAsync(new() { Sort = sort })));
    }

    [Fact]
    public async Task Catalog_GoesByCategoriesThenByVariants()
    {
        using (var db = Db())
        {
            db.ProductCategories.AddRange(new ProductCategory { Id = 2, Name = "Грамоти", Order = 4 }, new ProductCategory { Id = 3, Name = "Значки", Order = 2 });
            db.Products.AddRange(
                new Product { Id = 6, Name = "Грамота", CategoryId = 2, Popular = true },
                new Product { Id = 7, Name = "Значок", CategoryId = 3 });
            db.SaveChanges();
        }
        await Variants(3, 4, 5);
        Change(1, p => p.Popular = true);
        async Task<string> Shown() => string.Join(' ', (await Shop().GetAllAsync(new() { OnePerGroup = true })).Items.Select(p => p.Id));

        Assert.Equal("3 1 2 7 6", await Shown());
        Change(2, p => p.Availability = ProductAvailability.OutOfStock);
        Assert.Equal("3 1 7 6 2", await Shown());
    }

    [Fact]
    public async Task Catalog_ShowsTheVariantThatFitsTheFilter()
    {
        await Variants(1, 2, 3);
        Change(1, p => p.Color = "blue");
        Change(3, p => p.Color = "white");
        async Task<string> Shown(string? color = null) => Sorted(await Shop().GetAllAsync(new() { OnePerGroup = true, Color = color }));

        Assert.Equal("3", await Shown("white"));
        Change(2, p => p.Popular = true);
        Assert.Equal("2 4 5", await Shown());
        Change(2, p => p.Availability = ProductAvailability.OutOfStock);
        Assert.Equal("1 4 5", await Shown());

        // A hidden one neither stands for the group nor is counted
        Change(1, p => p.IsDeleted = true);
        Change(2, p => p.IsDeleted = true);
        var last = (await Shop().GetAllAsync(new() { OnePerGroup = true })).Items.Single(p => p.Id == 3);
        Assert.Null(last.VariantCount);
    }

    /// <summary>The card shows the others in turn: those that can be ordered, fit the filter and the shape of the card, and have a photo</summary>
    [Fact]
    public async Task Card_HasTheOtherVariantsToShow()
    {
        await Variants(1, 2, 3, 4, 5);
        foreach (var id in new[] { 1, 2, 3, 4, 5 }) Change(id, p => (p.ImageKey, p.Color) = ($"{id}.jpg", id > 3 ? "white" : "blue"));
        Change(2, p => p.Popular = true);
        async Task<string> Others(string? color = null) => string.Join(' ',
            (await Shop().GetAllAsync(new() { OnePerGroup = true, Color = color })).Items.Single().VariantPreviews!.Select(v => v.Id));

        Assert.Equal("3 4 5 1", await Others());
        Assert.Equal("5", await Others("white"));
        Change(3, p => p.Availability = ProductAvailability.OutOfStock);
        Change(4, p => p.ImageKey = null);
        Assert.Equal("5 1", await Others());
        Change(2, p => p.PreviewWide = true);
        Change(1, p => p.PreviewWide = true);
        Assert.Equal("1", await Others());
        Change(2, p => p.ImageKey = null);
        Assert.Equal("", await Others());
    }

    [Fact]
    public async Task Related_ShowsOneVariantOfAGroup()
    {
        await Variants(1, 2, 3);
        Assert.Equal([3, 5], (await Shop().GetRelatedAsync(4)).Select(p => p.Id));
    }

    [Fact]
    public async Task PictureIsChosenBeforeTheColorOfItsBackground()
    {
        await Variants(1, 3, 5);
        foreach (var (id, picture, color) in new[] { (1, "Глобус", "blue"), (3, "Ранець", "white"), (5, "Ранець", "white") })
            Change(id, p => (p.Color, p.Attributes) = (color, [new("Колір", id == 1 ? "Синій" : "Білий"), new("Зображення", picture), new("Діаметр", $"{id} см")]));
        async Task<ProductResponse> Card() => (await Shop().GetAllAsync(new() { OnePerGroup = true })).Items.Single(p => p.VariantCount is not null);

        Assert.Equal(["Зображення", "Колір", "Діаметр"], (await Shop().GetByIdAsync(1))!.Variants![0].Values.Keys);
        Assert.Empty((await Card()).VariantColors!); // the picture already decides the colour

        Change(5, p => (p.Color, p.Attributes) = ("red", [new("Колір", "Червоний"), new("Зображення", "Ранець")]));
        Assert.Equal(["blue", "white", "red"], (await Card()).VariantColors!);
    }

    [Fact]
    public async Task NameGivenByHand_IsChosenFirst()
    {
        foreach (var (id, name) in new[] { (1, "Звичайний"), (2, "Із гербом"), (3, "На присосці") })
            Change(id, p => p.Attributes = [.. p.Attributes, new("Варіант", name)]);
        await Variants(1, 2, 3);
        Assert.Equal("Варіант", (await Shop().GetByIdAsync(1))!.Variants![0].Values.Keys.First());
    }

    [Fact]
    public async Task LowestPrice_IsOfWhatCanBeOrdered()
    {
        await Variants(1, 2, 3);
        Change(2, p => (p.Price, p.Availability) = (20, ProductAvailability.OutOfStock));
        Change(3, p => p.Price = 40);
        async Task<decimal?> From() => (await Shop().GetAllAsync(new() { OnePerGroup = true })).Items.Single(p => p.VariantCount is not null).VariantPriceFrom;

        Assert.Equal(40, await From());
        foreach (var id in new[] { 1, 3 }) Change(id, p => p.Availability = ProductAvailability.OutOfStock);
        Assert.Equal(20, await From());
    }

    private static string Sorted(PagedResponse<ProductResponse> list) => string.Join(' ', list.Items.Select(p => p.Id).Order());

    [Fact]
    public async Task HiddenVariant_IsNotOffered()
    {
        await Variants(1, 2);
        Change(2, p => p.IsDeleted = true);
        Assert.Null((await Shop().GetByIdAsync(1))!.Variants);
        Assert.Equal([false, true], (await Admin().GetProductAsync(1))!.Variants.Select(v => v.IsDeleted));
    }

    [Fact]
    public async Task ListOfVariants_IsTheWholeGroup()
    {
        await Variants(1, 2, 3);
        Assert.Equal("1 1 1 - -", Groups());
        await Variants(1, 2, 4);
        Assert.Equal("1 1 - 1 -", Groups());
        await Variants(5, 4); // 4 moves to another group
        Assert.Equal("1 1 - 5 5", Groups());
        await Variants(3, 1); // 2 is left alone
        Assert.Equal("3 - 3 5 5", Groups());
        await Variants(4); // so is 5
        Assert.Equal("3 - 3 - -", Groups());
    }

    [Fact]
    public async Task ProductThatLeft_CanStartAnotherGroup()
    {
        await Variants(1, 2, 3);
        await Variants(1);
        Assert.Equal("- 1 1 - -", Groups());
        await Variants(1, 4);
        Assert.Equal("1-2 1 1 1-2 -", Groups());
        await Assert.ThrowsAsync<ArgumentException>(() => Variants(1, 77));
    }

    [Fact]
    public async Task OutOfStock_CannotBeOrdered_ButStaysInTheCatalog()
    {
        Assert.Equal(ProductAvailability.MadeToOrder, (await Shop().GetByIdAsync(1))!.Availability);
        Change(1, p => p.Availability = ProductAvailability.OutOfStock);

        var priced = (await new OrderPricingService(Db()).PriceAsync([new() { ProductId = 1, Qty = 1 }])).Single();
        Assert.Contains("немає в наявності", priced.Error);
        await Assert.ThrowsAsync<ArgumentException>(() => new CartService(Db(), NullLogger<CartService>.Instance).AddAsync(1, new() { ProductId = 1, Qty = 1 }));

        Assert.Equal(1, (await Shop().GetAllAsync(new ProductQueryParams())).Items.Last().Id);
        Assert.DoesNotContain(1, (await Shop().GetRelatedAsync(2)).Select(p => p.Id));
    }

    [Fact]
    public async Task Sku_BelongsToOneProduct_AndIsSearched()
    {
        var request = Request();
        request.Sku = "  СТ-016 ";
        Assert.Equal("СТ-016", (await Admin().UpdateProductAsync(1, request)).Sku);
        await Admin().UpdateProductAsync(1, request); // its own code is not taken

        request.Sku = "ст-016";
        Assert.Contains("ID 1", (await Assert.ThrowsAsync<ArgumentException>(() => Admin().UpdateProductAsync(2, request))).Message);
        Assert.Contains("ID 1", Assert.Single((await Import(["ID", "Артикул"], 2, "ст-016")).Errors));

        Assert.Equal([1], (await Admin().GetProductsAsync(1, 20, search: "ст-01")).Items.Select(p => p.Id));
        Assert.Equal([3], (await Admin().GetProductsAsync(1, 20, search: "3")).Items.Select(p => p.Id));
        Assert.Equal([4], (await Admin().GetProductsAsync(1, 20, search: "4 стрічка")).Items.Select(p => p.Id));
    }

    [Fact]
    public async Task RequestWithoutTheNewFields_KeepsThem_EmptyTextClears()
    {
        Change(1, p => (p.Sku, p.Availability, p.VariantGroup, p.WeightGrams) = ("A1", ProductAvailability.InStock, "Х", 20));
        var saved = await Admin().UpdateProductAsync(1, Request());
        Assert.Equal(("A1", ProductAvailability.InStock, "Х", 20), (saved.Sku, saved.Availability, saved.VariantGroup, saved.Package.WeightGrams));

        var request = Request();
        (request.Sku, request.VariantGroup, request.Package) = ("", " ", new());
        saved = await Admin().UpdateProductAsync(1, request);
        Assert.Equal((null, null, null), (saved.Sku, saved.VariantGroup, saved.Package.WeightGrams));
    }

    [Fact]
    public async Task Excel_FillsThemIn_AndAPriceListKeepsThem()
    {
        string[] headers = ["ID", "Артикул", "Наявність", "Група варіантів", "Вага, г", "Довжина пакування, см", "Ширина пакування, см", "Висота пакування, см"];
        var row = await Import(headers, 1, 16, "в наявності", "3Д атлас", "25 ", "20,5", 10, 1);
        Assert.Empty(row.Errors);
        await Import(["ID", "Ціна"], 1, 70);

        var saved = (await Admin().GetProductAsync(1))!;
        Assert.Equal((70, "16", ProductAvailability.InStock, "3Д атлас"), (saved.Price, saved.Sku, saved.Availability, saved.VariantGroup));
        Assert.Equal((25, 20.5m, 10m, 1m), (saved.Package.WeightGrams, saved.Package.LengthCm, saved.Package.WidthCm, saved.Package.HeightCm));

        await Import(headers, 1, "-", "-", "-", "-", "-", null, null);
        saved = (await Admin().GetProductAsync(1))!;
        Assert.Equal((null, ProductAvailability.MadeToOrder, null, null), (saved.Sku, saved.Availability, saved.VariantGroup, saved.Package.WeightGrams));
        Assert.Equal((null, 10m), (saved.Package.LengthCm, saved.Package.WidthCm));

        Assert.Equal(4, (await Import(headers, 2, "?", "десь", null, 0, "1,25", null, null)).Errors.Count);
    }

    [Theory]
    [InlineData("СТ-016/2", 20, 5, true)]
    [InlineData("a b.c_d", 30_000, 120, true)]
    [InlineData("<b>", 20, 5, false)]
    [InlineData("A", 0, 5, false)]
    [InlineData("A", 20, 121, false)]
    public void Validates(string sku, int weight, int length, bool valid)
    {
        var request = Request();
        (request.Sku, request.Package) = (sku, new() { WeightGrams = weight, LengthCm = length });
        Assert.Equal(valid, new SaveProductRequestValidator().Validate(request).IsValid);
        request.Availability = "maybe";
        Assert.False(new SaveProductRequestValidator().Validate(request).IsValid);
    }

    private static Product Packed(int? grams, decimal? length = null, decimal? width = null, decimal? height = null) =>
        new() { WeightGrams = grams, PackageLengthCm = length, PackageWidthCm = width, PackageHeightCm = height };

    [Fact]
    public void Parcel_HoldsEverything()
    {
        // 30 ribbons of 200 cm³ and one medal box
        var parcel = ParcelEstimate.Of([("Стрічка", Packed(25, 20, 10, 1), 30), ("Медаль", Packed(110, 5, 12.5m, 12.5m), 1)]);
        Assert.Equal(0.9m, parcel.Weight);
        Assert.True(parcel.Length * parcel.Width * parcel.Height >= 30 * 200 + 782, $"{parcel}");
        Assert.True(parcel is { Length: 20, Width: >= 13, Height: >= 5 }, $"{parcel}");
        Assert.Equal((0.1m, 3, 2, 1), (ParcelEstimate.Of([("Значок", Packed(5, 2.5m, 2, 0.3m), 1)]) is var one ? one.Weight : 0, one.Length, one.Width, one.Height));
        // Ten thousand boxes do not fit into one parcel, and counting still ends
        Assert.Equal(120, ParcelEstimate.Of([("Кубок", Packed(900, 30, 20, 20), 10_000)]).Height);
    }

    [Fact]
    public void Parcel_IsNotGuessed_WhenSomethingIsUnknown()
    {
        var parcel = ParcelEstimate.Of([("Стрічка", Packed(25), 30), ("Свій значок", null, 1)]);
        Assert.Equal((null, null), (parcel.Weight, parcel.Length));
        Assert.Equal(["Свій значок"], parcel.NoWeight);
        Assert.Equal(["Стрічка", "Свій значок"], parcel.NoSize);
        Assert.Null(ParcelEstimate.Of([]).Weight);
    }

    [Fact]
    public async Task OrderDetails_HaveTheCodeAndTheParcel()
    {
        Change(1, p => (p.Sku, p.WeightGrams, p.IsDeleted) = ("A1", 50, true));
        using (var db = Db())
        {
            db.Orders.Add(new Order
            {
                Id = 1, OrderNumber = "1", OrderStatus = new() { Name = "Нове" }, DeliveryMethod = new() { Slug = "nova-poshta" }, PaymentMethod = new() { Slug = "iban" },
                Items = [new() { ProductId = 1, Name = "Стрічка", Quantity = 5, Price = 60 }],
            });
            db.SaveChanges();
        }
        var order = (await Admin().GetOrderAsync(1))!;
        Assert.Equal((1L, "A1", 0.3m, null), (order.Items[0].ProductId, order.Items[0].Sku, order.Parcel!.Weight, order.Parcel.Length));
    }
}
