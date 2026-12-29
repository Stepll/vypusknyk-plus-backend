using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Assistant;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class ProductAssistantTests
{
    private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly Mock<IRemoteImages> _remote = new();
    private long _admin = 2;

    public ProductAssistantTests()
    {
        using var db = Db();
        db.ProductCategories.AddRange(
            new ProductCategory { Id = 1, Name = "Стрічки", Order = 1, Subcategories = [new() { Id = 7, Name = "Для вчителів" }] },
            new ProductCategory { Id = 2, Name = "Медалі", Order = 2 });
        db.Products.AddRange(
            new Product { Id = 1, Name = "Стрічка «Патріот»", CategoryId = 1, SubcategoryId = 7, Price = 60.5m, Description = "Опис", Attributes = [new("Матеріал", "Атлас"), new("Моя", "так")] },
            new Product { Id = 2, Name = "Медаль", CategoryId = 2, Price = 90, IsDeleted = true });
        db.SaveChanges();
        _remote.Setup(r => r.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => (new MemoryStream([1]), "image/png"));
    }

    private AppDbContext Db() => new(_options);

    // Every call of a tool is a separate request
    private ProductAssistant Sut()
    {
        var db = Db();
        var current = new Mock<ICurrentAdminProvider>();
        current.Setup(c => c.GetCurrent()).Returns((_admin, "Олена"));
        return new(db, new ProductSheetService(db, Mock.Of<IImageService>()), new AdminService(db, Mock.Of<IImageService>(), Mock.Of<IEmailService>(), Mock.Of<IBackgroundTaskRunner>()),
            _remote.Object, _cache, current.Object,
            Options.Create(new EmailSettings { AdminPanelUrl = "https://admin.example/" }));
    }

    private static async Task<JsonElement> Read(Task<object> answer) =>
        JsonSerializer.SerializeToElement(await answer, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    private Task<JsonElement> Preview(params AssistantProduct[] products) => Read(Sut().PreviewAsync([.. products]));
    private Task<JsonElement> Save(JsonElement preview) => Read(Sut().SaveAsync(preview.GetProperty("preview_id").GetString()));
    private List<Product> Products() { using var db = Db(); return [.. db.Products.IgnoreQueryFilters().Include(p => p.Images).OrderBy(p => p.Id)]; }

    private static AssistantProduct Ribbon(string name = "Стрічка нова", params string[] photos) => new()
    {
        Name = name, PriceUah = 72.5m, Category = "стрічки", Subcategory = "Для вчителів", Description = "Рядок\nдругий", FilterColor = "Синьо-жовтий", Tags = ["атлас", "вчителю"], IsNew = true,
        Characteristics = [new() { Name = "Ширина", Value = "10 см" }, new() { Name = "матеріал", Value = "Атлас" }], PhotoLinks = [.. photos],
    };

    [Fact]
    public async Task NewProduct_IsSavedHidden_OnlyAfterThePreview()
    {
        var preview = await Preview(Ribbon());
        Assert.False(preview.GetProperty("done").GetBoolean());
        Assert.Equal(1, preview.GetProperty("new").GetInt32());
        Assert.Contains("Ціна: 72,5", preview.GetProperty("products")[0].GetProperty("changes").ToString());
        Assert.Contains("прихованим", preview.GetProperty("products")[0].GetProperty("result").GetString());
        Assert.Equal(2, Products().Count);

        var saved = await Save(preview);
        var p = Products()[^1];
        Assert.True(p.IsDeleted);
        Assert.Equal(("Стрічка нова", 72.5m, 1, 1L, (long?)7, "blue-yellow", "Рядок\nдругий", true, false), (p.Name, p.Price, p.MinOrder, p.CategoryId, p.SubcategoryId, p.Color, p.Description, p.IsNew, p.Popular));
        Assert.Equal("Матеріал: Атлас, Ширина: 10 см", string.Join(", ", p.Attributes));
        Assert.Equal("атлас, вчителю", string.Join(", ", p.Tags));
        Assert.Equal($"https://admin.example/products/{p.Id}", saved.GetProperty("products")[0].GetProperty("url").GetString());
        Assert.Contains("Активний", saved.GetProperty("next").GetString());
    }

    [Fact]
    public async Task Change_TouchesOnlyWhatIsGiven()
    {
        var preview = await Preview(new AssistantProduct { Id = 1, PriceUah = 65, Characteristics = [new() { Name = "Моя", Value = "-" }, new() { Name = "Колір", Value = "Синій" }, new() { Name = "Матеріал" }] });
        var row = preview.GetProperty("products")[0];
        Assert.Equal("Ціна: 60,5 → 65|Колір: порожньо → Синій|Моя: так → порожньо", string.Join("|", row.GetProperty("changes").EnumerateArray().Select(c => c.GetString())));
        Assert.Contains("покупці", row.GetProperty("result").GetString());
        await Save(preview);
        var p = Products()[0];
        Assert.Equal(("Стрічка «Патріот»", 65m, "Опис", false, (long?)7), (p.Name, p.Price, p.Description, p.IsDeleted, p.SubcategoryId));
        Assert.Equal("Матеріал: Атлас, Колір: Синій", string.Join(", ", p.Attributes.OrderBy(a => a.Name == "Колір")));
    }

    [Fact]
    public async Task HiddenProduct_CantBeOpened()
    {
        var preview = await Preview(new AssistantProduct { Name = "медаль", PriceUah = 95, Characteristics = [new() { Name = "Статус", Value = "Активний" }, new() { Name = " ціна: ", Value = "1" }] });
        Assert.Equal(2, preview.GetProperty("products")[0].GetProperty("id").GetInt64());
        Assert.Equal(2, preview.GetProperty("products")[0].GetProperty("warnings").GetArrayLength());
        await Save(preview);
        Assert.Equal((95m, true, 0), (Products()[1].Price, Products()[1].IsDeleted, Products()[1].Attributes.Count));
    }

    [Fact]
    public async Task Mistakes_AreExplained_AndTheRestIsSaved()
    {
        var preview = await Preview(new AssistantProduct { Name = "Без ціни", Category = "Стрічки" }, new AssistantProduct { Name = "Кубок", PriceUah = 5, Category = "Кубки" }, Ribbon(), Ribbon("СТРІЧКА НОВА"),
            new AssistantProduct { Id = 99, PriceUah = 1 }, new AssistantProduct { Id = 1, PriceUah = 60.5m });
        Assert.Equal((1, 0, 1, 4), (preview.GetProperty("new").GetInt32(), preview.GetProperty("changed").GetInt32(), preview.GetProperty("unchanged").GetInt32(), preview.GetProperty("with_errors").GetInt32()));
        var rows = preview.GetProperty("products");
        Assert.Contains("ціну", rows[0].GetProperty("errors").ToString());
        Assert.Contains("Є: Стрічки, Медалі", rows[1].GetProperty("errors").ToString());
        Assert.Contains("списку вище", rows[3].GetProperty("errors").ToString());
        Assert.Contains("99", rows[4].GetProperty("errors").ToString());
        Assert.Equal(1, (await Save(preview)).GetProperty("products").GetArrayLength());
        Assert.Equal(3, Products().Count);

        Assert.Equal(JsonValueKind.Null, (await Preview(new AssistantProduct { Id = 1, PriceUah = 60.5m })).GetProperty("preview_id").ValueKind);
        await Assert.ThrowsAsync<ArgumentException>(() => Preview());
        await Assert.ThrowsAsync<ArgumentException>(() => Preview(new AssistantProduct { PriceUah = 5 }));
        await Assert.ThrowsAsync<ArgumentException>(() => Preview([.. Enumerable.Range(0, 51).Select(i => Ribbon("Стрічка " + i))]));
    }

    [Fact]
    public async Task UnknownCharacteristic_IsPointedOut()
    {
        var preview = await Preview(new AssistantProduct { Id = 1, Characteristics = [new() { Name = "Матеріял:", Value = "Шовк" }, new() { Name = "Колір", Value = "Синій" }, new() { Name = "колір", Value = "Білий" }] });
        Assert.Equal("Матеріял", Assert.Single(preview.GetProperty("new_characteristic_names").EnumerateArray()).GetString());
        Assert.Contains("двічі", preview.GetProperty("products")[0].GetProperty("warnings").ToString());
        await Save(preview);
        Assert.Contains(Products()[0].Attributes, a => a is { Name: "Матеріял", Value: "Шовк" });
        Assert.Contains(Products()[0].Attributes, a => a is { Name: "Колір", Value: "Синій" });
    }

    [Fact]
    public async Task Save_NeedsAPreviewOfTheSameAdmin()
    {
        var preview = await Preview(Ribbon());
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sut().SaveAsync("nope"));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Sut().SaveAsync(null));
        _admin = 3;
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Save(preview));
        Assert.Equal(2, Products().Count);
    }

    [Fact]
    public async Task Save_ShowsAgain_WhenProductsChangedMeanwhile()
    {
        var preview = await Preview(new AssistantProduct { Id = 1, PriceUah = 65 });
        using (var db = Db()) { db.Products.Single(p => p.Id == 1).Price = 80; db.SaveChanges(); }
        var again = await Save(preview);
        Assert.False(again.GetProperty("done").GetBoolean());
        Assert.Contains("80 → 65", again.GetProperty("products")[0].GetProperty("changes").ToString());
        Assert.Equal(80, Products()[0].Price);
        Assert.True((await Save(again)).GetProperty("done").GetBoolean());
        Assert.Equal(65, Products()[0].Price);
    }

    [Fact]
    public async Task Photos_AreAddedInParts_AndOnce()
    {
        _remote.Setup(r => r.DownloadAsync("https://a/bad.png", It.IsAny<CancellationToken>())).ThrowsAsync(new ArgumentException("Сайт відповів помилкою 404"));
        string[] Links(string site, int count) => [.. Enumerable.Range(0, count).Select(i => $"https://{site}/{i}.png")];
        var preview = await Preview(Ribbon("Перша", [.. Links("a", 14), "https://a/bad.png", "photo.jpg"]), Ribbon("Друга", Links("b", 10)));
        Assert.Contains("photo.jpg", preview.GetProperty("products")[0].GetProperty("warnings").ToString());
        Assert.Equal(15, preview.GetProperty("products")[0].GetProperty("photos_to_add").GetInt32());

        var first = await Save(preview);
        Assert.Equal((19, 5), (first.GetProperty("photos_added").GetInt32(), first.GetProperty("photos_left").GetInt32()));
        Assert.Contains("ще раз", first.GetProperty("next").GetString());
        for (var i = 0; i < 2; i++) // a repeated call after everything is done changes nothing
        {
            var last = await Save(preview);
            Assert.Equal((24, 0), (last.GetProperty("photos_added").GetInt32(), last.GetProperty("photos_left").GetInt32()));
            Assert.Contains("404", Assert.Single(last.GetProperty("photos_failed").EnumerateArray()).GetProperty("problem").GetString());
        }
        Assert.Equal((4, 14, 10), (Products().Count, Products()[2].Images.Count, Products()[3].Images.Count));
    }

    [Fact]
    public async Task Photo_IsTriedAgain_AfterAFailureOfTheStorage()
    {
        var broken = true;
        _remote.Setup(r => r.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(() => broken ? throw new InvalidOperationException() : Task.FromResult((new MemoryStream([1]), "image/png")));
        var preview = await Preview(new AssistantProduct { Id = 1, PhotoLinks = ["https://a/1.png"] });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Save(preview));
        broken = false;
        Assert.Equal(1, (await Save(preview)).GetProperty("photos_added").GetInt32());
        Assert.Single(Products()[0].Images);
    }

    [Fact]
    public async Task Products_AreFound_WithWhatIsNotFilled()
    {
        var all = await Read(Sut().ProductsAsync(null, null, null, 50));
        Assert.Equal((2, 1), (all.GetProperty("found").GetInt32(), all.GetProperty("hidden").GetInt32()));
        var ribbon = Assert.Single((await Read(Sut().ProductsAsync("патріот \"", "СТРІЧКИ", false, 50))).GetProperty("products").EnumerateArray());
        Assert.Equal("фото", ribbon.GetProperty("not_filled").GetString());
        Assert.Equal("Матеріал: Атлас", ribbon.GetProperty("characteristics")[0].GetString());
        Assert.Equal(0, (await Read(Sut().ProductsAsync("медаль", null, false, 50))).GetProperty("found").GetInt32());
        Assert.Contains("Стрічки", (await Assert.ThrowsAsync<ArgumentException>(() => Sut().ProductsAsync(null, "Кубки", null, 50))).Message);
    }

    [Fact]
    public async Task Fields_ShowTheSetOfTheCategory()
    {
        var all = await Read(Sut().FieldsAsync(null));
        Assert.Equal((2, JsonValueKind.Null), (all.GetProperty("categories").GetArrayLength(), all.GetProperty("characteristics").ValueKind));
        var ribbons = await Read(Sut().FieldsAsync("стрічки"));
        Assert.Contains("Ширина", ribbons.GetProperty("characteristics").ToString());
        Assert.Equal("Моя", Assert.Single(ribbons.GetProperty("other_characteristics_in_use").EnumerateArray()).GetString());
    }
}
