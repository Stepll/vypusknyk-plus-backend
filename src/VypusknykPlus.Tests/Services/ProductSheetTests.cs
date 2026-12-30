using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.EntityFrameworkCore;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class ProductSheetTests
{
    private readonly DbContextOptions<AppDbContext> _options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    public ProductSheetTests()
    {
        using var db = Db();
        db.ProductCategories.AddRange(
            new ProductCategory { Id = 1, Name = "Стрічки", Order = 1, Subcategories = [new() { Id = 7, Name = "Для нагородження" }, new() { Id = 8, Name = "Для вчителів", Order = 1 }] },
            new ProductCategory { Id = 2, Name = "Медалі", Order = 2, Subcategories = [new() { Id = 9, Name = "За навчання" }] });
        db.Products.AddRange(
            new Product
            {
                Id = 1, Name = "Стрічка «Патріот»", CategoryId = 1, SubcategoryId = 7, Price = 60.5m, MinOrder = 10, Color = "blue-yellow", Popular = true, Description = "Перший рядок\nдругий",
                Tags = ["атлас", "іменна"], Attributes = [new("Матеріал", "Атлас"), new("Рік на виробі", "2027"), new("Моя", "так")],
                Images = [new() { Id = 1, ImageKey = "products/1/a.png", IsPreview = true }, new() { Id = 2, ImageKey = "products/1/b.png", Source = "https://example.com/b.png" }],
            },
            new Product { Id = 2, Name = "Медаль", CategoryId = 2, Price = 90, IsDeleted = true });
        db.SaveChanges();
    }

    private AppDbContext Db() => new(_options);

    private ProductSheetService Service()
    {
        var images = new Mock<IImageService>();
        images.Setup(i => i.GetPublicUrl(It.IsAny<string>())).Returns((string key) => "https://shop/storage/" + key);
        return new ProductSheetService(Db(), images.Object);
    }

    private static ProductImportSheet Sheet(string name, params object?[][] rows) =>
        new(name, [.. rows.Select(r => r.Select(c => JsonSerializer.SerializeToElement(c)).ToList())]);

    private Task<ProductImportResponse> Import(bool save, params ProductImportSheet[] sheets) => Service().ImportAsync(new() { Sheets = [.. sheets] }, save);

    private async Task<ProductImportRow> One(object?[] headers, object?[] cells, bool save = true, string sheet = "Стрічки") =>
        Assert.Single((await Import(save, Sheet(sheet, headers, cells))).Rows);

    private Product Saved(long id)
    {
        using var db = Db();
        return db.Products.IgnoreQueryFilters().Single(p => p.Id == id);
    }

    private static List<ProductImportSheet> Read(byte[] file)
    {
        using var book = new XLWorkbook(new MemoryStream(file));
        return [.. book.Worksheets.Select(s => Sheet(s.Name, [.. s.Rows(1, s.LastRowUsed()!.RowNumber())
            .Select(r => r.Cells(1, s.LastColumnUsed()!.ColumnNumber()).Select(c => c.Value.IsNumber ? c.Value.GetNumber() : c.Value.IsText ? c.Value.GetText() : (object?)null).ToArray())]))];
    }

    [Fact]
    public async Task RemovedProduct_IsNotExported_AndItsNameIsFree()
    {
        Assert.Empty((await One(["ID", "Статус"], [2, "Видалений"])).Errors);
        Assert.Equal((true, true), (Saved(2).IsDeleted, Saved(2).IsRemoved));
        Assert.Equal([1L], (await Service().ImportAsync(new() { Sheets = Read(await Service().ExportAsync(true)) }, false)).Rows.Select(r => r.ProductId!.Value));

        var again = await One(["Назва", "Ціна", "Категорія"], ["Медаль", 95, "Медалі"]);
        Assert.Equal((ProductImportRow.New, true), (again.Status, again.ProductId != 2));

        await One(["ID", "Статус"], [2, "Прихований"]);
        Assert.Equal((true, false), (Saved(2).IsDeleted, Saved(2).IsRemoved));
    }

    [Fact]
    public async Task ExportedFile_ChangesNothing()
    {
        var bytes = await Service().ExportAsync(true);
        using (var document = SpreadsheetDocument.Open(new MemoryStream(bytes), false)) Assert.Empty(new OpenXmlValidator().Validate(document).Select(e => e.Description));
        var file = Read(bytes);
        Assert.Equal(["Як заповнювати", "Списки", "Стрічки", "Медалі"], file.Select(s => s.Name));
        var result = await Service().ImportAsync(new() { Sheets = file }, true);
        Assert.Empty(result.UnknownColumns);
        Assert.Equal([(1L, ProductImportRow.Same), (2L, ProductImportRow.Same)], result.Rows.Select(r => (r.ProductId!.Value, r.Status)));
        Assert.Equal((true, "blue-yellow", 10), (Saved(2).IsDeleted, Saved(1).Color, Saved(1).MinOrder));
    }

    [Fact]
    public async Task EmptyFile_HasHeadersAndNoProducts()
    {
        var file = Read(await Service().ExportAsync(false));
        Assert.Contains("Діаметр", file.Single(s => s.Name == "Медалі").Rows.Single().Select(c => c.GetString()));
        Assert.DoesNotContain("Колір для фільтра", file.Single(s => s.Name == "Медалі").Rows.Single().Select(c => c.GetString()));
        Assert.Empty((await Service().ImportAsync(new() { Sheets = file }, true)).Rows);
    }

    [Fact]
    public async Task PriceList_ChangesOnlyThePrice()
    {
        // Found by the name: other quotes and letter case do not matter
        var row = await One(["Назва", "Ціна"], ["стрічка \"патріот\"", "1 070,50 грн"]);
        Assert.Equal((ProductImportRow.Changed, 1L), (row.Status, row.ProductId));
        Assert.Contains(new ProductImportChange("Ціна", "60,5", "1070,5"), row.Changes);
        var saved = Saved(1);
        Assert.Equal((1070.5m, 10, "blue-yellow", 7L, true), (saved.Price, saved.MinOrder, saved.Color, saved.SubcategoryId, saved.Popular));
        Assert.Equal((3, 2), (saved.Attributes.Count, saved.Tags.Length));
    }

    [Fact]
    public async Task EmptyCell_KeepsTheValue_AndADashClearsIt()
    {
        var row = await One(["ID", "Опис", "Теги", "Матеріал", "Рік на виробі", "Колір для фільтра", "Підкатегорія"], [1, "", "-", "", "—", "-", "-"]);
        Assert.Equal(ProductImportRow.Changed, row.Status);
        var saved = Saved(1);
        Assert.Equal(("Перший рядок\nдругий", null, null, 0), (saved.Description, saved.Color, saved.SubcategoryId, saved.Tags.Length));
        Assert.Equal(["Матеріал", "Моя"], saved.Attributes.Select(a => a.Name));
    }

    [Fact]
    public async Task Preview_SavesNothing()
    {
        Assert.Equal(ProductImportRow.Changed, (await One(["ID", "Ціна"], [1, 99], save: false)).Status);
        Assert.Equal(ProductImportRow.New, (await One(["Назва", "Ціна"], ["Нова", 99], save: false)).Status);
        using var db = Db();
        Assert.Equal((60.5m, 2), (Saved(1).Price, db.Products.IgnoreQueryFilters().Count()));
    }

    [Fact]
    public async Task NewProduct_TakesTheCategoryOfTheSheet_AndSecondTimeIsTheSameProduct()
    {
        object?[] headers = ["Назва*", "Ціна", "Мін. замовлення (шт)", "Підкатегорія", "Теги", "Новинка", "Статус", "Ширина", "Матеріал", "Фото"];
        object?[] cells = ["Стрічка «Зірка»", 65, "5", "для вчителів", "а, б; а", true, "Прихований", 10.5, "Сатин", "https://example.com/1.jpg, https://example.com/2.jpg, фото 3.png,4.webp"];
        var row = await One(headers, cells);
        Assert.Equal((ProductImportRow.New, true), (row.Status, row.Hidden));
        Assert.Equal(["https://example.com/1.jpg", "https://example.com/2.jpg", "фото 3.png", "4.webp"], row.Photos);
        var saved = Saved(row.ProductId!.Value);
        Assert.Equal((1L, 8L, 5, true, true), (saved.CategoryId, saved.SubcategoryId, saved.MinOrder, saved.IsNew, saved.IsDeleted));
        Assert.Equal([new("Матеріал", "Сатин"), new("Ширина", "10,5")], saved.Attributes); // in the order of the set
        Assert.Equal("а|б", string.Join("|", saved.Tags));

        cells[^1] = null;
        var again = await One(headers, cells);
        Assert.Equal((ProductImportRow.Same, row.ProductId), (again.Status, again.ProductId));
    }

    [Fact]
    public async Task Photos_AreAddedOnce()
    {
        var row = await One(["ID", "Фото"], [1, "https://old-address/storage/products/1/a.png, https://example.com/b.png https://example.com/c.png"]);
        Assert.Equal(["https://example.com/c.png"], row.Photos);
        Assert.Equal((ProductImportRow.Changed, 0), (row.Status, row.Changes.Count));
        Assert.Contains("не схоже", Assert.Single((await One(["ID", "Фото"], [1, "фото потім"])).Errors));
    }

    [Theory]
    [InlineData("ID", 99, "Товару з ID 99 немає")]
    [InlineData("Ціна", "багато", "Ціна: «багато» не схоже на число")]
    [InlineData("Ціна", "1,234", "не схоже на число")]
    [InlineData("Ціна", 0, "Вкажіть ціну")]
    [InlineData("Мін. кількість", 2.5, "цілим числом")]
    [InlineData("Категорія", "Кубки", "Є: Стрічки, Медалі")]
    [InlineData("Підкатегорія", "За навчання", "немає «За навчання». Є: Для нагородження, Для вчителів")]
    [InlineData("Колір для фільтра", "Хакі", "немає кольору «Хакі»")]
    [InlineData("Популярний", "може", "має бути «Так» або «Ні»")]
    [InlineData("Статус", "?", "має бути «Активний», «Прихований» або «Видалений»")]
    [InlineData("Ширина", "#N/A", "помилкою формули")]
    public async Task Mistake_IsExplained_AndTheRowIsNotSaved(string column, object value, string message)
    {
        var headers = new List<object?> { "Назва", "Ціна" };
        var cells = new List<object?> { "Нова", 50 };
        if (headers.IndexOf(column) is >= 0 and var at) cells[at] = value;
        else { headers.Add(column); cells.Add(value); }

        var row = await One([.. headers], [.. cells]);
        Assert.Equal(ProductImportRow.Error, row.Status);
        Assert.Contains(message, Assert.Single(row.Errors));
        using var db = Db();
        Assert.Equal(2, db.Products.IgnoreQueryFilters().Count());
    }

    [Fact]
    public async Task GoodRows_AreSavedNextToABadOne_AndAProductMayStandOnlyOnce()
    {
        var result = await Import(true, Sheet("Мій прайс", ["Прайс на 2027"], [], ["Назва", "Ціна", "Категорія"], ["Перша", 10, "Медалі"], ["Друга", "?", "Медалі"], [null, null, null], ["перша", 20, "Медалі"], ["Без категорії", 5, ""]));
        Assert.Equal([(4, "new"), (5, "error"), (7, "error"), (8, "error")], result.Rows.Select(r => (r.Row, r.Status)));
        Assert.Contains("рядку 4 аркуша «Мій прайс»", result.Rows[2].Errors.Single());
        Assert.Equal("Вкажіть категорію", result.Rows[3].Errors.Single());
        Assert.Equal(10, Saved(result.Rows[0].ProductId!.Value).Price);
    }

    [Fact]
    public async Task OtherCategory_ClearsTheFormerSubcategory()
    {
        var row = await One(["ID", "Категорія"], [1, "Медалі"]);
        Assert.Contains(new ProductImportChange("Підкатегорія", "Для нагородження", ""), row.Changes);
        Assert.Equal((2L, (long?)null), (Saved(1).CategoryId, Saved(1).SubcategoryId));
    }

    [Fact]
    public async Task UnknownColumn_BecomesACharacteristicOnlyWhenAsked()
    {
        var sheet = Sheet("Стрічки", ["ID", "Код_товару", "Порожня", "Категорія ID"], [1, "A-1", "", 1]);
        var result = await Import(true, sheet);
        Assert.Equal(("Код_товару", ProductImportRow.Same), (Assert.Single(result.UnknownColumns), result.Rows[0].Status));
        result = await Service().ImportAsync(new() { Sheets = [sheet], AddUnknown = true }, true);
        Assert.Equal(ProductImportRow.Changed, result.Rows[0].Status);
        Assert.Equal(new("Код_товару", "A-1"), Saved(1).Attributes[^1]);
    }

    [Fact]
    public async Task FileWithoutATable_IsRefused()
    {
        Assert.Contains("Назва", (await Assert.ThrowsAsync<ArgumentException>(() => Import(false, Sheet("Аркуш1", ["щось"], [1])))).Message);
        Assert.Contains("дві колонки", (await Assert.ThrowsAsync<ArgumentException>(() => Import(false, Sheet("Аркуш1", ["Назва", "Ціна", "ціна, грн"])))).Message);
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("172.18.0.3", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("2002:0a00:0001::", false)]
    [InlineData("2a00:1450:4001::1", true)]
    public void Photos_ComeOnlyFromPublicAddresses(string address, bool allowed) => Assert.Equal(allowed, RemoteImages.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("http://localhost/a.png")]
    [InlineData("http://127.0.0.1:9000/a.png")]
    [InlineData("file:///etc/passwd")]
    public async Task Photo_FromTheServerItself_IsRefused(string url) =>
        await Assert.ThrowsAsync<ArgumentException>(() => new RemoteImages(new HttpClient(RemoteImages.CreateHandler())).DownloadAsync(url));

    [Fact]
    public void SharedLinks_LeadToThePhoto()
    {
        Assert.Equal("https://drive.google.com/uc?export=download&id=1aB-c_D", RemoteImages.Direct("https://drive.google.com/file/d/1aB-c_D/view?usp=sharing"));
        Assert.Equal("https://drive.google.com/uc?export=download&id=1aB", RemoteImages.Direct("https://drive.google.com/open?id=1aB"));
        Assert.Equal("https://www.dropbox.com/s/x/a.jpg?dl=1", RemoteImages.Direct("https://www.dropbox.com/s/x/a.jpg?dl=0"));
    }
}
