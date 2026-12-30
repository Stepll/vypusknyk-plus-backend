using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Services;

/// <param name="BasePrice">Price of one item without the per-name extra.</param>
/// <param name="LineTotal">Price of the whole line.</param>
/// <param name="Error">Why the item can't be ordered, or null.</param>
/// <param name="Tiers">Prices by quantity, only for ribbons.</param>
public record PricedItem(decimal BasePrice, decimal LineTotal, string? Error = null, List<PriceTier>? Tiers = null);

public interface IOrderPricingService
{
    /// <summary>Prices items from the database, in the same order. Client prices are ignored.</summary>
    Task<List<PricedItem>> PriceAsync(IReadOnlyList<CreateOrderItemRequest> items);
}

/// <summary>
/// Source of truth for prices. The constants mirror the storefront:
/// CartStore.ts, badgeData.ts, certificateData.ts — change them together.
/// </summary>
public class OrderPricingService(AppDbContext db) : IOrderPricingService
{
    public const decimal NamedExtra = 20;
    public const decimal BadgeBase = 25;
    public const decimal BadgeNamedExtra = 10;
    public const decimal CertificateBase = 45;

    private const string OptionUnavailable = "обрана опція більше недоступна, створіть дизайн заново";

    public async Task<List<PricedItem>> PriceAsync(IReadOnlyList<CreateOrderItemRequest> items)
    {
        var ribbons = new RibbonPrices(await db.AppSettings.Where(s => s.Key.StartsWith("price_")).ToDictionaryAsync(s => s.Key, s => s.Value));
        var result = new List<PricedItem>(items.Count);
        foreach (var item in items)
            result.Add(await PriceItemAsync(item, ribbons));
        return result;
    }

    private async Task<PricedItem> PriceItemAsync(CreateOrderItemRequest item, RibbonPrices ribbons)
    {
        var (basePrice, tiers, error) = item switch
        {
            { ProductId: not null } => await ProductPriceAsync(item.ProductId.Value, CountNames(item.NamesData) > 0, ribbons),
            { RibbonCustomization: not null } => await RibbonPriceAsync(item.RibbonCustomization, item.NamesData, ribbons),
            { BadgeCustomization: not null } => NoTiers(await BadgePriceAsync(item.BadgeCustomization)),
            { CertificateCustomization: not null } => NoTiers(await CertificatePriceAsync(item.CertificateCustomization)),
            _ => (0m, null, "невідомий товар, додайте його в кошик ще раз"),
        };

        if (error is not null) return new PricedItem(0, 0, error);

        var named = Math.Min(CountNames(item.NamesData), item.Qty);
        if (tiers is null) return new PricedItem(basePrice, basePrice * item.Qty + NamedExtra * named);

        var price = RibbonPrices.For(tiers, item.Qty);
        return new PricedItem(price.Plain, price.Named * named + price.Plain * (item.Qty - named), Tiers: tiers);
    }

    private static (decimal, List<PriceTier>?, string?) NoTiers((decimal Price, string? Error) p) => (p.Price, null, p.Error);

    private async Task<(decimal, List<PriceTier>?, string?)> ProductPriceAsync(long productId, bool named, RibbonPrices ribbons)
    {
        var product = await db.Products.Where(p => p.Id == productId)
            .Select(p => new { p.Name, p.Price, Category = p.Category.Name, p.Attributes, p.Availability }).FirstOrDefaultAsync();
        if (product is null) return (0, null, "товар більше недоступний");
        if (product.Availability == ProductAvailability.OutOfStock) return (0, null, "немає в наявності, приберіть цей товар");
        if (RibbonPrices.TakesNames(product.Category, product.Name, product.Attributes)) return (product.Price, ribbons.Ready(product.Name, product.Price), null);
        return named && product.Category == RibbonPrices.RibbonCategory
            ? (0, null, "на цій стрічці імена не друкуємо, приберіть їх")
            : (product.Price, null, null);
    }

    private async Task<(decimal, List<PriceTier>?, string?)> RibbonPriceAsync(RibbonCustomization r, NamesData? names, RibbonPrices ribbons)
    {
        var material = await db.RibbonMaterials.Where(m => m.IsActive && m.Slug == r.Material)
            .Select(m => (decimal?)m.PriceModifier).FirstOrDefaultAsync();
        var color = await db.RibbonColors.Where(c => c.IsActive && c.Slug == r.Color)
            .Select(c => (decimal?)c.PriceModifier).FirstOrDefaultAsync();
        if (material is null || color is null) return (0, null, OptionUnavailable);

        var hasExtraText = !string.IsNullOrWhiteSpace(r.School)
            || !string.IsNullOrWhiteSpace(names?.Groups.FirstOrDefault()?.ClassName);

        return (0, ribbons.Designed(r.Material == "satin", r.PrintType == "3d", hasExtraText, material.Value + color.Value), null);
    }

    private async Task<(decimal, string?)> BadgePriceAsync(BadgeCustomization b)
    {
        var size = await db.BadgeSizes.Where(s => s.IsActive && s.Id == b.SizeId)
            .Select(s => (decimal?)s.PriceModifier).FirstOrDefaultAsync();
        var color = await db.BadgeTextColors.Where(c => c.IsActive && c.Id == b.TextColorId)
            .Select(c => (decimal?)c.PriceModifier).FirstOrDefaultAsync();
        if (size is null || color is null) return (0, OptionUnavailable);

        var hasNames = b.NamesCount > 0 || b.Names.Count > 0;
        return (BadgeBase + size.Value + color.Value + (hasNames ? BadgeNamedExtra : 0), null);
    }

    private async Task<(decimal, string?)> CertificatePriceAsync(CertificateCustomization c)
    {
        var template = await db.CertificateTemplates.Where(t => t.IsActive && t.Id == c.TemplateId)
            .Select(t => (decimal?)t.PriceModifier).FirstOrDefaultAsync();
        var paper = await db.CertificatePaperTypes.Where(p => p.IsActive && p.Id == c.PaperTypeId)
            .Select(p => (decimal?)p.PriceModifier).FirstOrDefaultAsync();
        var font = await db.CertificateFonts.Where(f => f.IsActive && f.Id == c.FontId)
            .Select(f => (decimal?)f.PriceModifier).FirstOrDefaultAsync();
        if (template is null || paper is null || font is null) return (0, OptionUnavailable);

        return (CertificateBase + template.Value + paper.Value + font.Value, null);
    }

    public static bool HasNames(CreateOrderItemRequest item) =>
        CountNames(item.NamesData) > 0
        || item.BadgeCustomization is { } b && (b.NamesCount > 0 || b.Names.Count > 0)
        || item.CertificateCustomization is { } c && (c.NamesCount > 0 || c.Names.Count > 0);

    private static int CountNames(NamesData? data) =>
        data?.Groups.Sum(g => g.Names.Split('\n').Count(n => !string.IsNullOrWhiteSpace(n))) ?? 0;
}
