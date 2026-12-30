using Microsoft.EntityFrameworkCore;
using Moq;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class ProductPreviewTests
{
    private static readonly PreviewCrop Crop = new(0.1, 0.25, 0.8, 0.3);
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly AdminService _sut;

    public ProductPreviewTests()
    {
        _db.ProductCategories.Add(new ProductCategory { Id = 1, Name = "Стрічки" });
        _db.Products.AddRange(
            new Product
            {
                Id = 1, Name = "З фото", CategoryId = 1, Price = 60, ImageKey = "a",
                Images = [new() { Id = 1, ImageKey = "a", IsPreview = true }, new() { Id = 2, ImageKey = "b" }],
            },
            new Product { Id = 2, Name = "Без фото", CategoryId = 1, Price = 60 });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        _sut = new AdminService(_db, Mock.Of<IImageService>(), Mock.Of<IEmailService>(), Mock.Of<IBackgroundTaskRunner>());
    }

    [Fact]
    public async Task SavesTheShapeAndTheZone()
    {
        await _sut.SetProductPreviewAsync(1, new() { Wide = true, Crop = Crop });
        _db.ChangeTracker.Clear();

        var saved = (await _sut.GetProductAsync(1))!;
        Assert.Equal((true, Crop), (saved.PreviewWide, saved.PreviewCrop));
    }

    [Fact]
    public async Task AnotherMainPhoto_ClearsTheZone_ButKeepsTheShape()
    {
        await _sut.SetProductPreviewAsync(1, new() { Wide = true, Crop = Crop });
        Assert.Equal(Crop, (await _sut.SetPreviewImageAsync(1, 1)).PreviewCrop); // it is the main one already
        var changed = await _sut.SetPreviewImageAsync(1, 2);
        Assert.Equal((true, null), (changed.PreviewWide, changed.PreviewCrop));

        await _sut.SetProductPreviewAsync(1, new() { Wide = true, Crop = Crop });
        Assert.Equal(Crop, (await _sut.DeleteProductImageAsync(1, 1)).PreviewCrop);
        Assert.Null((await _sut.DeleteProductImageAsync(1, 2)).PreviewCrop);
    }

    [Fact]
    public async Task ZoneNeedsAPhoto() =>
        await Assert.ThrowsAsync<ArgumentException>(() => _sut.SetProductPreviewAsync(2, new() { Wide = false, Crop = Crop }));

    [Theory]
    [InlineData(0, 0, 1, 1, true)]
    [InlineData(0.5, 0.5, 0.5, 0.5, true)]
    [InlineData(-0.1, 0, 0.5, 0.5, false)]
    [InlineData(0.6, 0, 0.5, 0.5, false)]
    [InlineData(0, 0.6, 0.5, 0.5, false)]
    [InlineData(0, 0, 0, 0.5, false)]
    public void ZoneMustBeInsideThePhoto(double x, double y, double width, double height, bool valid)
    {
        var validator = new ProductPreviewRequestValidator();
        Assert.Equal(valid, validator.Validate(new ProductPreviewRequest { Wide = true, Crop = new(x, y, width, height) }).IsValid);
        Assert.False(validator.Validate(new ProductPreviewRequest()).IsValid);
    }
}
