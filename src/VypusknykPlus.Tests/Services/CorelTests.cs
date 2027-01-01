using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Corel;
using VypusknykPlus.Application.ValueObjects;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class CorelTests
{
    private const string Name = "Прізвище ім'я", Class = "11 клас", School = "Ваш ліцей";

    private static byte[] Design(params RibbonPrint[] ribbons)
    {
        var result = new MemoryStream();
        RibbonSheet.FromDesign(new("Випускник 2027", "Georgia", RibbonEmblems.Svg(2), null), ribbons, result);
        return result.ToArray();
    }

    private static List<CdrObject> Objects(byte[] file) => new CdrPage(CdrFile.Open(new MemoryStream(file))).Objects;
    private static List<string> Texts(byte[] file) => [.. Objects(file).Select(o => o.Text?.Value).OfType<string>()];
    private static CdrObject Find(byte[] file, string text) => Objects(file).Single(o => o.Text?.Value == text);

    private static byte[] FromTemplate(byte[] file, RibbonFields fields, params RibbonPrint[] ribbons)
    {
        var result = new MemoryStream();
        RibbonSheet.FromTemplate(CdrFile.Open(new MemoryStream(file)), [.. Objects(file).Select(o => o.Id)], fields, ribbons, result);
        return result.ToArray();
    }

    /// <summary>One ribbon with the sample texts, as in the files of the shop</summary>
    private static readonly byte[] Template = Design(new RibbonPrint(Name, Class, School));
    private static readonly RibbonFields Fields = new(Find(Template, Name).Id, Find(Template, Class).Id, Find(Template, School).Id);

    [Fact]
    public void FileIsWrittenBackAsItWas()
    {
        var saved = new MemoryStream();
        CdrFile.Open(new MemoryStream(Template)).Save(saved);
        Assert.Equal(Parts(Template), Parts(saved.ToArray()));

        static Dictionary<string, string> Parts(byte[] file)
        {
            using var zip = new ZipArchive(new MemoryStream(file));
            return zip.Entries.ToDictionary(e => e.FullName, e =>
            {
                using var content = new MemoryStream();
                using (var part = e.Open()) part.CopyTo(content);
                return Convert.ToBase64String(content.ToArray());
            });
        }
    }

    [Fact]
    public void OtherFilesAreRefused()
    {
        Assert.Throws<ArgumentException>(() => CdrFile.Open(new MemoryStream("не Corel"u8.ToArray())));
        var zip = new MemoryStream();
        using (var z = new ZipArchive(zip, ZipArchiveMode.Create, true)) z.CreateEntry("word/document.xml");
        Assert.Throws<ArgumentException>(() => CdrFile.Open(new MemoryStream(zip.ToArray())));
        // A file cut in the middle while it was being sent
        Assert.Throws<ArgumentException>(() => CdrFile.Open(new MemoryStream(Template[..(Template.Length / 2)])));
    }

    [Fact]
    public void EveryNameGetsARibbon()
    {
        List<(string, string)> groups = [("11-А", "Перший Ім'я\n\n Друга Ім'я \n"), ("11-Б", "Третій Ім'я")];
        Assert.Equal([new("Перший Ім'я", "11-А", "Ліцей"), new("Друга Ім'я", "11-А", "Ліцей"), new("Третій Ім'я", "11-Б", "Ліцей")], RibbonPrint.Of(groups, " Ліцей ", 3));
        // One of the ordered ribbons is without a name
        Assert.Equal(new("", "", "Ліцей"), RibbonPrint.Of(groups, "Ліцей", 4)[^1]);
        Assert.Equal([new("", "", "")], RibbonPrint.Of([], null, 25));
        Assert.Equal([new("", "9-В", "")], RibbonPrint.Of([("9-В", "")], "", 25));
    }

    [Fact]
    public void ConstructorRibbons_LieOneUnderAnother()
    {
        var file = Design(new("Перший Ім'я", "11-А", "Ліцей"), new("Друга Ім'я", "11-Б", "Ліцей"));
        Assert.Equal(["Випускник 2027", "Перший Ім'я", "11-А", "Ліцей", "Випускник 2027", "Друга Ім'я", "11-Б", "Ліцей"], Texts(file));

        var (first, second) = (Find(file, "Перший Ім'я"), Find(file, "Друга Ім'я"));
        Assert.Equal(120, first.Matrix.Y / 10_000 - second.Matrix.Y / 10_000, 3);
        Assert.Equal(first.Box.CenterX, second.Box.CenterX, 3);
        Assert.Equal("Georgia", first.Text!.Style["character"]!["latin"]!["font"]!.ToString());

        // Two objects with one number would share a text
        var objects = Objects(file);
        Assert.Equal(objects.Count, objects.Select(o => o.Id).Distinct().Count());
        Assert.Equal(8, objects.Select(o => o.Text?.ObjectId).OfType<uint>().Distinct().Count());
    }

    [Fact]
    public void ManyRibbons_StayWhereCorelCanShowThem()
    {
        var file = Design([.. Enumerable.Range(1, 250).Select(i => new RibbonPrint($"Ім'я {i}", "", ""))]);
        Assert.All(Objects(file), o => Assert.InRange(o.Box.Bottom, -22_000, 200));
        Assert.Equal(Find(file, "Ім'я 1").Box.Top, Find(file, "Ім'я 101").Box.Top, 3);
        Assert.True(Find(file, "Ім'я 101").Box.Left > Objects(Template).Max(o => o.Box.Right));
    }

    [Fact]
    public void Template_GetsTheTextsOfTheOrder()
    {
        var file = FromTemplate(Template, Fields, new("Коротке Ім'я", "9-Б", "Школа"), new("Інше Ім'я", "9-В", "Школа"));
        Assert.Equal(["Випускник 2027", "Коротке Ім'я", "9-Б клас", "Школа", "Випускник 2027", "Інше Ім'я", "9-В клас", "Школа"], Texts(file));
        // The middle stays where the sample had it, the size too
        var (sample, text) = (Find(Template, Name), Find(file, "Коротке Ім'я"));
        Assert.Equal(sample.Box.CenterX - Find(Template, "Випускник 2027").Box.Left, text.Box.CenterX - Objects(file)[Ids(Template).IndexOf(Find(Template, "Випускник 2027").Id)].Box.Left, 2);
        Assert.Equal(sample.Text!.Style["character"]!["latin"]!["size"]!.ToString(), text.Text!.Style["character"]!["latin"]!["size"]!.ToString());
    }

    [Fact]
    public void LongTextGetsSmaller_AndDoesNotReachItsNeighbour()
    {
        var school = "Комунальний заклад загальної середньої освіти «Зразковий ліцей №5 міста Прикладове»";
        var file = FromTemplate(Template, Fields, new RibbonPrint("Ім'я", "11-А", school));
        var text = Find(file, school);
        Assert.True(Size(text) < Size(Find(Template, School)));
        Assert.True(text.Box.Left > Find(file, "11-А клас").Box.Right);
        Assert.Equal(text.Matrix, text.Text!.Matrix);

        static double Size(CdrObject o) => double.Parse(o.Text!.Style["character"]!["latin"]!["size"]!.ToString());
    }

    [Theory]
    [InlineData("11-Б", "11-Б клас")]
    [InlineData("9", "9 клас")]
    [InlineData("4 В", "4 В клас")]
    [InlineData("11-Б клас", "11-Б клас")]
    [InlineData("група «Сонечко»", "група «Сонечко»")]
    public void Class_IsPrintedWithTheWord(string ordered, string printed) =>
        Assert.Equal(["Випускник 2027", printed], Texts(FromTemplate(Template, Fields, new RibbonPrint("", ordered, ""))));

    [Fact]
    public void LongName_LeavesTheCapitalLetterFree()
    {
        var name = "Дуже-Довге-Прізвище Ім'я-Та-Ще-Одне-Ім'я По-Батькові";
        var file = FromTemplate(Template, Fields, new RibbonPrint(name, "", ""));
        var (text, main) = (Find(file, name).Box, Find(file, "Випускник 2027").Box);
        Assert.InRange(text.Left, main.Left + main.Width * 0.1, main.Left + main.Width * 0.3);
    }

    [Fact]
    public void LinkedObjects_AreAllInTheFile()
    {
        // The sample file still has the pairs of the file that it was made from
        var file = CdrFile.Blank();
        Assert.NotEmpty(file.Links.Pairs);
        Assert.Empty(CdrFile.Open(new MemoryStream(Design(new RibbonPrint("Ім'я", "", "")))).Links.Pairs);

        // A pair made of the two objects that are there
        var (first, second) = file.Links.Pairs.First();
        var objects = new CdrPage(file).Objects;
        BitConverter.GetBytes(first).CopyTo(objects.Single(o => o.Text is not null).Chunk.Child("spnd")!.Data, 0);
        objects.Single(o => o.Text is null).Chunk.Children.Add(new() { Id = "spnd", InlineLength = 4, Data = [.. BitConverter.GetBytes(second), 0, 0, 0, 0] });
        var result = new MemoryStream();
        RibbonSheet.FromTemplate(file, [.. objects.Select(o => o.Id)], new(null, null, null), [new("", "", ""), new("", "", "")], result);

        file = CdrFile.Open(new MemoryStream(result.ToArray()));
        var numbers = new CdrPage(file).Objects.Chunk(2).Select(r => r.Select(o => BitConverter.ToUInt32(o.Chunk.Child("spnd")!.Data)).ToHashSet()).ToList();
        Assert.Equal(2, file.Links.Pairs.Count());
        Assert.All(file.Links.Pairs.Zip(numbers, (pair, ribbon) => ribbon.SetEquals([pair.First, pair.Second])), Assert.True);
    }

    [Fact]
    public void SampleThatLeansALittle_GetsStraight()
    {
        var leaning = Turned(Template, 0.9);
        var (sample, text) = (Find(leaning, School), Find(FromTemplate(leaning, Fields, new RibbonPrint("", "", "Школа")), "Школа"));
        Assert.NotEqual(0, sample.Matrix.C);
        Assert.Equal((1, 0, 1), (Math.Round(text.Matrix.A, 6), text.Matrix.C, Math.Round(text.Matrix.D, 6)));
        Assert.Equal(text.Matrix, text.Text!.Matrix);
    }

    private static byte[] Turned(byte[] template, double degrees)
    {
        var file = CdrFile.Open(new MemoryStream(template));
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        var school = new CdrPage(file).Objects.Single(o => o.Text?.Value == School);
        school.Matrix = school.Matrix with { A = cos, B = -sin, C = sin, D = cos };
        var result = new MemoryStream();
        file.Save(result);
        return result.ToArray();
    }

    [Fact]
    public async Task OnlyTextsThatStandAlmostStraight_CanBeChanged()
    {
        foreach (var (degrees, can) in new[] { (0.9, true), (-2, true), (10, false), (180, false) })
        {
            var page = await _sut.GetPageAsync((await _sut.AddFileAsync("файл.cdr", Turned(Template, degrees))).Id);
            Assert.Equal(can, page.Objects.Single(o => o.Id == Fields.School).Texts![0].CanChange);
        }
    }

    [Fact]
    public void TooManyShapes_AreRefusedBeforeTheyTakeTheMemory()
    {
        var shapes = Objects(Template).Count;
        var error = Assert.Throws<ArgumentException>(() => FromTemplate(Template, Fields, [.. Enumerable.Repeat(new RibbonPrint("Ім'я", "", ""), 300_000 / shapes + 1)]));
        Assert.Contains("завеликий", error.Message);
    }

    [Fact]
    public void WithoutNames_TheSampleIsRemoved() =>
        Assert.Equal(["Випускник 2027", "11-А клас"], Texts(FromTemplate(Template, Fields, new RibbonPrint("", "11-А", ""))));

    [Fact]
    public void TemplateWithoutAPlaceForNames_GetsThemAbove()
    {
        var plain = Design(new RibbonPrint("", "", ""));
        var file = FromTemplate(plain, new(null, null, null), new RibbonPrint("Ім'я", "11-А", "Ліцей"));
        Assert.Equal(["Випускник 2027", "Ім'я", "11-А клас", "Ліцей"], Texts(file));
        var main = Find(file, "Випускник 2027").Box;
        Assert.True(Find(file, "Ім'я").Box.Bottom > main.Top);
        Assert.True(Find(file, "11-А клас").Box.Top < main.Bottom);
    }

    [Fact]
    public void SvgShapes_KeepTheirPlace()
    {
        var shapes = SvgShapes.Read("""<svg viewBox="0 0 10 20"><g transform="translate(2 4)"><rect width="4" height="8"/></g><path fill="none" d="M0 0h5v5z"/></svg>""", 100, 100);
        var points = Assert.Single(shapes).Points;
        // 10 x 20 is put in the middle of 100 x 100: five times larger, 25 from the left
        Assert.Equal((35, 20, 55, 60), (points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y)));
    }

    [Fact]
    public void Picture_ShowsTextsAsTheyAre()
    {
        var file = CdrFile.Open(new MemoryStream(Design(new RibbonPrint("<b>Ім'я</b> & \"Ко\"", "", ""))));
        var svg = XDocument.Parse(CdrPicture.Draw(file, new CdrPage(file).Objects)).Root!;
        Assert.Contains("<b>Ім'я</b> & \"Ко\"", svg.Elements().Where(e => e.Name.LocalName == "text").Select(e => e.Value));
        Assert.NotEmpty(svg.Elements().Where(e => e.Name.LocalName == "path"));
    }

    [Theory]
    [InlineData("CMYK,USER,0,100,100,0,100,id", "#ff0000")]
    [InlineData("CMYK255,USER,255,0,0,0,100,id", "#00ffff")]
    [InlineData("SPOT,PANTONEC,15,100,id,~,PANTONE Process Yellow C,2,CMYK255,USER,0,0,255,0,100,id,~,RGB255,USER,245,230,23,100,id", "#f5e617")]
    public void Picture_HasTheColoursOfTheFile(string colour, string expected)
    {
        var file = CdrFile.Blank();
        var curve = new CdrPage(file).Objects.Single(o => o.Text is null);
        var style = curve.Properties.StyleJson!;
        style["fill"]!["primaryColor"] = colour;
        curve.Properties.StyleJson = style;
        Assert.Contains($"fill=\"{expected}\"", CdrPicture.Draw(file, [curve]));
    }

    // --- The service ---

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Dictionary<string, byte[]> _stored = [];
    private readonly Mock<IImageService> _images = new();
    private readonly CorelService _sut;

    public CorelTests()
    {
        var storage = new Mock<IPrivateFiles>();
        storage.Setup(s => s.SaveAsync(It.IsAny<string>(), It.IsAny<Stream>(), default)).Callback((string key, Stream content, CancellationToken _) =>
        {
            var copy = new MemoryStream();
            content.CopyTo(copy);
            _stored[key] = copy.ToArray();
        });
        storage.Setup(s => s.CopyToAsync(It.IsAny<string>(), It.IsAny<Stream>(), default)).Returns((string key, Stream to, CancellationToken _) => to.WriteAsync(_stored[key]).AsTask());
        storage.Setup(s => s.DeleteAsync(It.IsAny<string>(), default)).Callback((string key, CancellationToken _) => _stored.Remove(key));
        _sut = new(_db, storage.Object, _images.Object, NullLogger<CorelService>.Instance);

        _db.ProductCategories.AddRange(new ProductCategory { Id = 1, Name = "Стрічки" }, new ProductCategory { Id = 2, Name = "Медалі" });
        _db.Products.AddRange(
            new Product { Id = 1, Name = "Стрічка №1", CategoryId = 1 }, new Product { Id = 2, Name = "Стрічка №2", CategoryId = 1, IsDeleted = true },
            new Product { Id = 3, Name = "Медаль", CategoryId = 2 });
        _db.OrderStatuses.Add(new OrderStatus { Id = 1, Name = "Нове" });
        _db.DeliveryMethods.Add(new DeliveryMethod { Id = 1, Name = "Пошта" });
        _db.PaymentMethods.Add(new PaymentMethod { Id = 1, Name = "Оплата" });
        _db.Orders.Add(new Order
        {
            Id = 1, OrderNumber = "1234-5678", StatusId = 1, DeliveryMethodId = 1, PaymentMethodId = 1,
            Items =
            [
                new() { Id = 1, ProductId = 1, Name = "З іменами", Quantity = 1, NamesData = new() { School = "Ліцей", Groups = [new() { ClassName = "11-А", Names = "Перший Ім'я" }] } },
                new() { Id = 2, ProductId = 1, Name = "Без імен", Quantity = 5 },
                new() { Id = 3, ProductId = 2, Name = "Без шаблону", Quantity = 5 },
                new() { Id = 4, ProductId = 3, Name = "Медаль", Quantity = 1 },
                new()
                {
                    Id = 5, Name = "З конструктора", Quantity = 1, RibbonCustomization = new() { MainText = "Випускниця 2027", Font = "italic", EmblemKey = 0, School = "Гімназія" },
                    NamesData = new() { Groups = [new() { ClassName = "9-А", Names = "Друга Ім'я" }] },
                },
            ],
        });
        _db.RibbonFonts.Add(new RibbonFont { Slug = "italic", FontFamily = "'Times New Roman', serif" });
        _db.RibbonEmblems.Add(new RibbonEmblem { Name = "Дзвіночок", SortOrder = 0, SvgKeyLeft = "emblems/1-left.svg" });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        _images.Setup(i => i.ReadTextAsync("emblems/1-left.svg", default)).ReturnsAsync(RibbonEmblems.Svg(1));
    }

    private async Task<(CorelFileResponse File, CorelTemplateResponse Named, CorelTemplateResponse Plain)> AddTemplatesAsync()
    {
        var named = await _sut.AddFileAsync("з іменами.cdr", Template);
        var plainFile = Design(new RibbonPrint("", "", ""));
        var plain = await _sut.AddFileAsync("без імен.cdr", plainFile);
        return (named,
            await _sut.SaveTemplateAsync(null, new() { Name = "№1", FileId = named.Id, ObjectIds = Ids(Template), NameObjectId = Fields.Name, ClassObjectId = Fields.Class, SchoolObjectId = Fields.School, ProductIds = [1] }),
            await _sut.SaveTemplateAsync(null, new() { Name = "№2", FileId = plain.Id, ObjectIds = Ids(plainFile), ProductIds = [1] }));
    }

    private static List<long> Ids(byte[] file) => [.. Objects(file).Select(o => o.Id)];

    [Fact]
    public async Task Order_IsPrintedFromTheTemplateOfItsProduct()
    {
        await AddTemplatesAsync();
        _db.ChangeTracker.Clear();
        Assert.Equal(["Випускник 2027", "Перший Ім'я", "11-А клас", "Ліцей"], Texts(await _sut.ForOrderItemAsync(1, 1)));
        Assert.Equal(["Випускник 2027"], Texts(await _sut.ForOrderItemAsync(1, 2)));

        var error = await Assert.ThrowsAsync<ArgumentException>(() => _sut.ForOrderItemAsync(1, 3));
        Assert.Contains("не вибрано шаблон", error.Message);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => _sut.ForOrderItemAsync(2, 1)); // another order

        var order = await new AdminService(_db, _images.Object, Mock.Of<IEmailService>(), Mock.Of<IBackgroundTaskRunner>()).GetOrderAsync(1);
        Assert.Equal([true, true, false, null, true], order!.Items.OrderBy(i => i.Id).Select(i => i.HasCorel));
    }

    [Fact]
    public async Task OneTemplate_ServesOrdersOfBothKinds()
    {
        var (_, named, plain) = await AddTemplatesAsync();
        await _sut.DeleteTemplateAsync(plain.Id);
        _db.ChangeTracker.Clear();
        Assert.Equal(["Випускник 2027"], Texts(await _sut.ForOrderItemAsync(1, 2)));
        var product = Assert.Single(await _db.Products.Where(p => p.Id == 1).ToListAsync());
        Assert.Equal((null, named.Id), (product.CorelTemplateId, product.CorelNamedTemplateId!.Value));
    }

    [Fact]
    public async Task ConstructorRibbon_HasItsFontAndEmblem()
    {
        var file = await _sut.ForOrderItemAsync(1, 5);
        Assert.Equal(["Випускниця 2027", "Друга Ім'я", "9-А", "Гімназія"], Texts(file));
        Assert.Equal("Times New Roman", Find(file, "Друга Ім'я").Text!.Style["character"]!["latin"]!["font"]!.ToString());
        Assert.Single(Objects(file).Where(o => o.Properties.Kind == CdrObject.Curve));

        _db.SavedDesigns.Add(new SavedDesign { Id = 1, UserId = 1, DesignName = "Мій", State = new() { MainText = "Клас", Font = "немає", EmblemKey = 5, Classes = [new() { ClassName = "1-А", Names = "А Б\nВ Г" }] } });
        await _db.SaveChangesAsync();
        Assert.Equal(["Клас", "А Б", "1-А", "Клас", "В Г", "1-А"], Texts(await _sut.ForDesignAsync(1)));
    }

    [Theory]
    [InlineData("Lobster", "Country Western Script Black")]
    [InlineData("Vypusk Script", "ArtScript")]
    [InlineData("Vypusk Script Bold", "Country Western Script Black")]
    [InlineData("Old Standard TT", "Clarendon Cn BT (Rus by me)")]
    [InlineData("EB Garamond", "Palatino Linotype")]
    [InlineData("Cormorant Infant", "Gabriola")]
    [InlineData("Great Vibes", "Great Vibes")]
    public void FreeFontOfTheSite_IsPrintedWithTheFontOfTheWorkshop(string free, string printed)
    {
        var result = new MemoryStream();
        RibbonSheet.FromDesign(new("Випускник 2027", free, RibbonEmblems.Svg(2), null), [new RibbonPrint("Ім'я", "11-А", "Ліцей")], result);
        Assert.All(Objects(result.ToArray()).Where(o => o.Text is not null), o => Assert.Equal(printed, o.Text!.Style["character"]!["latin"]!["font"]!.ToString()));
        Assert.NotEqual(FontWidths.Of("Випускник", "немає"), FontWidths.Of("Випускник", printed)); // its letters are measured
    }

    /// <summary>The workshop has no Ukrainian letters in the font with big curls, and names in it can't be read</summary>
    [Theory]
    [InlineData("Випускник 2027", "Copyist")]
    [InlineData("Класний керівник", "ArtScript")]
    public void FontWithCurls_IsOnlyForTextsItHasLettersFor(string text, string printed)
    {
        var result = new MemoryStream();
        RibbonSheet.FromDesign(new(text, "Vypusk Swash", RibbonEmblems.Svg(2), null), [new RibbonPrint("Ім'я", "11-А", "Ліцей")], result);
        Assert.Equal([printed, "ArtScript", "ArtScript", "ArtScript"],
            Objects(result.ToArray()).Where(o => o.Text is not null).Select(o => o.Text!.Style["character"]!["latin"]!["font"]!.ToString()).OrderBy(font => font != printed));
        Assert.NotEqual(FontWidths.Of("Випускник", "немає"), FontWidths.Of("Випускник", printed));
    }

    /// <summary>Other emblems are drawn once more as in a mirror, 3D print has another picture there</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RightEmblem_IsMirroredUnlessThePrintIs3D(bool is3D)
    {
        const string leftHalf = "<svg viewBox=\"0 0 100 100\"><path d=\"M0 0H50V100H0Z\"/></svg>";
        var result = new MemoryStream();
        RibbonSheet.FromDesign(new("Клас", "Georgia", leftHalf, leftHalf, is3D), [new RibbonPrint("", "", "")], result);
        var objects = Objects(result.ToArray());
        var text = objects.Single(o => o.Text is not null).Box;
        var (left, right) = (objects[0].Box, objects[1].Box);
        var gaps = (Before: text.Left - left.Right, After: right.Left - text.Right);
        Assert.True(left.Right < text.Left && right.Left > text.Right);
        Assert.Equal(!is3D, Math.Abs(gaps.Before - gaps.After) < 1);
        Assert.True(!is3D || gaps.After < gaps.Before);
    }

    [Fact]
    public async Task ProductsOfATemplate_AreTheOnesOnTheList()
    {
        var (file, named, _) = await AddTemplatesAsync();
        Assert.Equal([new(1, "Стрічка №1", true)], named.Products);

        SaveCorelTemplateRequest Request(List<long>? products) => new() { Name = "№1", FileId = file.Id, ObjectIds = Ids(Template), NameObjectId = Fields.Name, ProductIds = products };
        Assert.Equal([2L], (await _sut.SaveTemplateAsync(named.Id, Request([2]))).Products.Select(p => p.Id)); // hidden ones too
        Assert.Equal([2L], (await _sut.SaveTemplateAsync(named.Id, Request(null))).Products.Select(p => p.Id));

        await _sut.SetProductAsync(2, new() { TemplateId = named.Id });
        Assert.Equal([new(2, "Стрічка №2", false)], (await _sut.SaveTemplateAsync(named.Id, Request([2]))).Products); // put there by hand
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.SetProductAsync(2, new() { TemplateId = 99 }));
    }

    [Fact]
    public async Task Template_ChecksWhatIsChosen()
    {
        var file = await _sut.AddFileAsync("файл.cdr", Template);
        var emblem = Objects(Template).First(o => o.Text is null).Id;
        SaveCorelTemplateRequest Request(List<long> objects, long? name) => new() { Name = "№1", FileId = file.Id, ObjectIds = objects, NameObjectId = name };
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.SaveTemplateAsync(null, Request([1], null)));
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.SaveTemplateAsync(null, Request([emblem], Fields.Name))); // outside the ribbon
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.SaveTemplateAsync(null, Request(Ids(Template), emblem))); // not a text
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.SaveTemplateAsync(null, new() { Name = "№1", FileId = 99, ObjectIds = [1] }));
    }

    [Fact]
    public async Task Page_TellsWhereObjectsLie()
    {
        var file = await _sut.AddFileAsync("Шаблони.cdr", Template);
        Assert.Equal("Шаблони", file.Name);
        var page = await _sut.GetPageAsync(file.Id);
        Assert.Equal(Objects(Template).Count, page.Objects.Count);
        Assert.All(page.Objects, o => Assert.True(o.X >= 0 && o.Y >= 0 && o.X + o.Width <= page.Width && o.Y + o.Height <= page.Height));
        Assert.Equal(new CorelTextResponse(Fields.Name!.Value, Name, true), Assert.Single(page.Objects.Single(o => o.Id == Fields.Name).Texts!));

        using var unpacked = new StreamReader(new GZipStream(new MemoryStream(await _sut.GetFilePictureAsync(file.Id)), CompressionMode.Decompress), Encoding.UTF8);
        Assert.Contains(Name.Replace("'", "&apos;"), await unpacked.ReadToEndAsync());
    }

    [Fact]
    public async Task NewVersionOfAFile_KeepsTemplatesThatAreStillInIt()
    {
        var (file, named, _) = await AddTemplatesAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.DeleteFileAsync(file.Id));

        Assert.Empty((await _sut.ReplaceFileAsync(file.Id, "нова.cdr", Template)).Broken);
        Assert.Equal("нова", Assert.Single(await _sut.GetFilesAsync(), f => f.Id == file.Id).Name);
        Assert.NotEmpty(await _sut.GetTemplatePictureAsync(named.Id));

        // The place for a name is gone
        var without = FromTemplate(Template, Fields, new RibbonPrint("", "", ""));
        Assert.Equal(["№1"], (await _sut.ReplaceFileAsync(file.Id, "нова.cdr", without)).Broken);

        await _sut.DeleteTemplateAsync(named.Id);
        await _sut.DeleteFileAsync(file.Id);
        Assert.Equal(3, _stored.Count); // the other file, its picture and the picture of its template
    }

    [Fact]
    public async Task Example_ShowsMadeUpNames()
    {
        var (_, named, plain) = await AddTemplatesAsync();
        Assert.Equal(3, Texts(await _sut.GetExampleAsync(named.Id)).Count(t => t == "Випускник 2027"));
        Assert.Single(Texts(await _sut.GetExampleAsync(plain.Id)).Where(t => t == "Випускник 2027"));
    }
}
