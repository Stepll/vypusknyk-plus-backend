using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using VypusknykPlus.Api.Controllers;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class RibbonEmblemTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly AdminRibbonEmblemsController _sut;

    public RibbonEmblemTests()
    {
        _db.RibbonEmblems.AddRange(
            new RibbonEmblem { Name = "Дзвіночок", Slug = "bell", SortOrder = 0, Position = 10 },
            new RibbonEmblem { Name = "Зірка", Slug = "star", SortOrder = 1, Position = 510 },
            new RibbonEmblem { Name = "Сова", Slug = "owl", SortOrder = 2, Position = 520, IsDeleted = true });
        _db.SaveChanges();
        _sut = new(_db, Mock.Of<IImageService>());
    }

    public void Dispose() => _db.Dispose();

    private static T Body<T>(IActionResult result) => Assert.IsType<T>(Assert.IsType<OkObjectResult>(result).Value);

    [Fact]
    public async Task NewEmblem_NeverTakesTheNumberOfADeletedOne()
    {
        var first = Body<RibbonEmblemResponse>(await _sut.Create(new() { Name = "Корона", Slug = "crown" }));
        var second = Body<RibbonEmblemResponse>(await _sut.Create(new() { Name = "Перо", Slug = "feather", Position = 20 }));

        Assert.Equal((3, 530), (first.SortOrder, first.Position));
        Assert.Equal((4, 20), (second.SortOrder, second.Position));
    }

    [Fact]
    public async Task ChangingThePlace_KeepsTheNumberThatOrdersRemember()
    {
        var star = await _db.RibbonEmblems.SingleAsync(e => e.Slug == "star");
        var moved = Body<RibbonEmblemResponse>(await _sut.Update(star.Id, new() { Name = "Зірка", Slug = "star", Position = 5 }));
        Assert.Equal((1, 5), (moved.SortOrder, moved.Position));

        var untouched = Body<RibbonEmblemResponse>(await _sut.Update(star.Id, new() { Name = "Зірочка", Slug = "star" }));
        Assert.Equal((1, 5), (untouched.SortOrder, untouched.Position));
    }

    [Fact]
    public async Task Buyers_SeeEmblemsByPlace()
    {
        (await _db.RibbonEmblems.SingleAsync(e => e.Slug == "star")).Position = 5;
        await _db.SaveChangesAsync();
        Assert.Equal(["star", "bell"], await ShownAsync());
    }

    [Fact]
    public async Task HiddenEmblem_IsOnlyForRibbonsMadeEarlier()
    {
        (await _db.RibbonEmblems.SingleAsync(e => e.Slug == "star")).IsActive = false;
        await _db.SaveChangesAsync();
        Assert.Equal(["bell"], await ShownAsync());
        Assert.Equal(["bell", "star", "owl"], await ShownAsync(withHidden: true));
    }

    [Fact]
    public async Task DeletedEmblem_IsSeenInTheAdminOnlyByOrders()
    {
        Assert.Equal(["bell", "star"], await ListedAsync(false));
        Assert.Equal(["bell", "star", "owl"], await ListedAsync(true));

        async Task<IEnumerable<string>> ListedAsync(bool withDeleted) =>
            Assert.IsAssignableFrom<IEnumerable<RibbonEmblemResponse>>(Assert.IsType<OkObjectResult>(await _sut.GetAll(withDeleted)).Value).Select(e => e.Slug);
    }

    private async Task<IEnumerable<string>> ShownAsync(bool withHidden = false) => Assert.IsAssignableFrom<IEnumerable<RibbonEmblemResponse>>(
        Assert.IsType<OkObjectResult>(await new RibbonEmblemsController(_db, Mock.Of<IImageService>()).GetActive(withHidden)).Value).Select(e => e.Slug);
}
