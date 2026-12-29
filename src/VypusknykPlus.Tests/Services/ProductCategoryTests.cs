using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class ProductCategoryTests : IDisposable
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task NewCategories_GetTheirOwnIds()
    {
        var sut = new ProductCategoryService(_db);
        var first = await sut.CreateCategoryAsync(new() { Name = "Дзвоники", Order = 1 });
        var second = await sut.CreateCategoryAsync(new() { Name = "Кубки", Order = 2 });

        Assert.True(first.Id > 0);
        Assert.NotEqual(first.Id, second.Id);
    }
}
