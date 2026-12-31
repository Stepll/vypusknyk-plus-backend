using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

/// <summary>Prices of many products at once. The admin panel counts the new ones, here they are only checked and saved</summary>
public class ProductPriceService(AppDbContext db, IImageService images) : IProductPriceService
{
    private const int Batches = 20;

    public async Task<List<ProductPriceResponse>> GetAsync()
    {
        var ribbons = new RibbonPrices(await db.AppSettings.Where(s => s.Key.StartsWith("price_")).ToDictionaryAsync(s => s.Key, s => s.Value));
        var products = await db.Products.IgnoreQueryFilters().AsNoTracking().Where(p => !p.IsRemoved)
            .Include(p => p.Category).Include(p => p.Subcategory).OrderBy(p => p.Id).ToListAsync();

        return products.ConvertAll(p => new ProductPriceResponse
        {
            Id = p.Id, Name = p.Name, Sku = p.Sku, Price = p.Price, ImageUrl = images.GetPublicUrl(p.ImageKey),
            CategoryId = p.CategoryId, CategoryName = p.Category.Name, SubcategoryId = p.SubcategoryId, SubcategoryName = p.Subcategory?.Name,
            Availability = p.Availability, Popular = p.Popular, IsNew = p.IsNew, IsDeleted = p.IsDeleted, VariantGroup = p.VariantGroup, Attributes = p.Attributes,
            NamedPrice = RibbonPrices.TakesNames(p.Category.Name, p.Name, p.Attributes) ? ribbons.NamedPrice(p.Name) : null,
        });
    }

    public async Task<ProductPricesSaved> SaveAsync(IReadOnlyCollection<ProductPriceChange> items)
    {
        var ids = items.Select(i => i.Id).ToList();
        var products = await db.Products.IgnoreQueryFilters().Where(p => ids.Contains(p.Id) && !p.IsRemoved).ToDictionaryAsync(p => p.Id);
        var (changed, skipped) = (0, new List<long>());

        // Loaded and saved, not updated with one query: this way each product gets its line in the history
        foreach (var item in items)
        {
            if (!products.TryGetValue(item.Id, out var product) || product.Price != item.Was) skipped.Add(item.Id);
            else if (product.Price != item.Price)
            {
                product.Price = item.Price;
                product.UpdatedAt = DateTime.UtcNow;
                changed++;
            }
        }
        await db.SaveChangesAsync();
        return new(changed, skipped);
    }

    // Lines of the history written by one save have the same time, so a table loaded from Excel is here too
    public async Task<List<ProductPricesBatch>> GetBatchesAsync()
    {
        var changes = db.AuditLogs.AsNoTracking()
            .Where(l => l.EntityType == nameof(Product) && l.Action == "Update" && l.ChangesJson != null && l.ChangesJson.Contains("\"field\":\"Price\""));
        var times = await changes.GroupBy(l => l.CreatedAt).Where(g => g.Count() > 1).OrderByDescending(g => g.Key).Take(Batches).Select(g => g.Key).ToListAsync();
        var logs = await changes.Where(l => times.Contains(l.CreatedAt)).OrderBy(l => l.EntityId).ToListAsync();

        return
        [
            .. logs.GroupBy(l => l.CreatedAt).OrderByDescending(g => g.Key)
                .Select(g => new ProductPricesBatch(g.Key, g.First().AdminName, [.. g.Select(Change)])),
        ];
    }

    private static ProductPriceChange Change(AuditLog log)
    {
        using var json = JsonDocument.Parse(log.ChangesJson!);
        var price = json.RootElement.EnumerateArray().First(c => c.GetProperty("field").GetString() == nameof(Product.Price));
        decimal Read(string key) => decimal.Parse(price.GetProperty(key).GetString()!.Replace(',', '.'), CultureInfo.InvariantCulture);
        return new(log.EntityId, Read("old"), Read("new"));
    }
}
