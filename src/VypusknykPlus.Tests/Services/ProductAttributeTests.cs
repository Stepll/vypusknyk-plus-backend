using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class ProductAttributeTests
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
        .AddInterceptors(new AuditInterceptor(Admin())).Options);
    private readonly AdminService _sut;

    private static ICurrentAdminProvider Admin()
    {
        var admin = new Mock<ICurrentAdminProvider>();
        admin.Setup(a => a.GetCurrent()).Returns((1L, "Адмін"));
        return admin.Object;
    }

    public ProductAttributeTests()
    {
        _sut = new AdminService(_db, Mock.Of<IImageService>(), Mock.Of<IEmailService>(), Mock.Of<IBackgroundTaskRunner>());
        _db.ProductCategories.AddRange(new ProductCategory { Id = 1, Name = "Стрічки", Order = 1 }, new ProductCategory { Id = 5, Name = "Значки для вчителів", Order = 2 },
            new ProductCategory { Id = 6, Name = "Подарунки", Order = 3 });
        _db.SaveChanges();
    }

    private static SaveProductRequest Request(params ProductAttribute[]? attributes) =>
        new() { Name = "Стрічка", Price = 60, CategoryId = 1, Tags = ["атлас", "іменна"], Attributes = attributes?.ToList() };

    [Fact]
    public async Task Save_KeepsTheOrder_AndDropsEmptyRows()
    {
        var saved = await _sut.CreateProductAsync(Request(new(" Ширина ", "10  см"), new("Матеріал", "Атлас"), new("Колір", " "), new("", "")));
        Assert.Equal([new("Ширина", "10 см"), new("Матеріал", "Атлас")], saved.Attributes);
    }

    [Fact]
    public async Task Update_WithoutAttributes_LeavesThem_AndAnEmptyListClearsThem()
    {
        var id = (await _sut.CreateProductAsync(Request(new ProductAttribute("Ширина", "10 см")))).Id;
        Assert.Single((await _sut.UpdateProductAsync(id, Request(null))).Attributes);
        Assert.Empty((await _sut.UpdateProductAsync(id, Request())).Attributes);
    }

    [Fact]
    public async Task Update_IsReadableInTheHistory()
    {
        var id = (await _sut.CreateProductAsync(Request(new ProductAttribute("Ширина", "10 см")))).Id;
        await _sut.UpdateProductAsync(id, Request(new("Ширина", "11 см"), new("Матеріал", "Атлас")));

        var logs = await _db.Set<AuditLog>().OrderBy(l => l.Id).Select(l => l.ChangesJson!).ToListAsync();
        Assert.Contains("атлас; іменна", JsonDocument.Parse(logs.Single(l => l.Contains("\"Tags\""))).RootElement.GetProperty("Tags").GetString());
        var change = JsonDocument.Parse(logs[^1]).RootElement.EnumerateArray().Single(c => c.GetProperty("field").GetString() == "Attributes");
        Assert.Equal(("Ширина: 10 см", "Ширина: 11 см; Матеріал: Атлас"), (change.GetProperty("old").GetString(), change.GetProperty("new").GetString()));
    }

    [Theory]
    [InlineData("Ширина", "ширина", "двічі")]
    [InlineData("Ширина", "", "Вкажіть назву")]
    public async Task Save_ExplainsWhatIsWrong(string first, string second, string message)
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(() => _sut.CreateProductAsync(Request(new(first, "10 см"), new(second, "11 см"))));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public async Task Sets_AreChosenByTheCategoryName_AndHaveNoRepeats()
    {
        var sets = (await _sut.GetProductAttributeSetsAsync()).ToDictionary(s => s.CategoryId, s => s.Attributes.Select(a => a.Name).ToList());
        Assert.Contains("Ширина", sets[1]);
        Assert.Contains("Діаметр", sets[5]);
        Assert.Contains("Склад набору", sets[6]);
        Assert.Contains(ProductAttributeSets.For("Прапорці та прапори"), a => a.Name == "Древко в комплекті");
        foreach (var name in new[] { "Стрічки", "Медалі", "Грамоти", "Аксесуари", "Значки", "Дзвоники", "Прапорці та прапори", "Кубки" })
        {
            var set = ProductAttributeSets.For(name);
            Assert.Equal(set.Count, ProductAttribute.Clean(set.Select(a => new ProductAttribute(a.Name, "є"))).Count);
            Assert.Contains(set, a => a.Name == "Для кого");
        }
    }
}
