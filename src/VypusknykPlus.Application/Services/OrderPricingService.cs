using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Services;

/// <param name="BasePrice">Price of one item without the per-name extra.</param>
/// <param name="LineTotal">Price of the whole line.</param>
/// <param name="Error">Why the item can't be ordered, or null.</param>
public record PricedItem(decimal BasePrice, decimal LineTotal, string? Error = null);

public interface IOrderPricingService
{
    /// <summary>Prices items from the database, in the same order. Client prices are ignored.</summary>
    Task<List<PricedItem>> PriceAsync(IReadOnlyList<CreateOrderItemRequest> items);
}

/// <summary>
/// Source of truth for prices. The constants mirror the storefront:
/// CartStore.ts, RibbonConstructor.tsx, badgeData.ts, certificateData.ts — change them together.
/// </summary>
public class OrderPricingService(AppDbContext db) : IOrderPricingService
{
    public const decimal NamedExtra = 20;
    public const decimal RibbonBase = 50;
    public const decimal RibbonSecondaryTextExtra = 20;
    public const decimal Ribbon3dPrintExtra = 20;
    public const decimal BadgeBase = 35;
    public const decimal BadgeNamedExtra = 10;
    public const decimal CertificateBase = 45;

    private const string OptionUnavailable = "обрана опція більше недоступна, створіть дизайн заново";

    public async Task<List<PricedItem>> PriceAsync(IReadOnlyList<CreateOrderItemRequest> items)
    {
        var result = new List<PricedItem>(items.Count);
        foreach (var item in items)
            result.Add(await PriceItemAsync(item));
        return result;
    }

    private async Task<PricedItem> PriceItemAsync(CreateOrderItemRequest item)
    {
        var (basePrice, error) = item switch
        {
            { ProductId: not null } => await ProductPriceAsync(item.ProductId.Value),
            { RibbonCustomization: not null } => await RibbonPriceAsync(item.RibbonCustomization, item.NamesData),
            { BadgeCustomization: not null } => await BadgePriceAsync(item.BadgeCustomization),
            { CertificateCustomization: not null } => await CertificatePriceAsync(item.CertificateCustomization),
            _ => (0m, "невідомий товар, додайте його в кошик ще раз"),
        };

        if (error is not null) return new PricedItem(0, 0, error);

        var named = Math.Min(CountNames(item.NamesData), item.Qty);
        return new PricedItem(basePrice, basePrice * item.Qty + NamedExtra * named);
    }

    private async Task<(decimal, string?)> ProductPriceAsync(long productId)
    {
        var price = await db.Products.Where(p => p.Id == productId).Select(p => (decimal?)p.Price).FirstOrDefaultAsync();
        return price is null ? (0, "товар більше недоступний") : (price.Value, null);
    }

    private async Task<(decimal, string?)> RibbonPriceAsync(RibbonCustomization r, NamesData? names)
    {
        var material = await db.RibbonMaterials.Where(m => m.IsActive && m.Slug == r.Material)
            .Select(m => (decimal?)m.PriceModifier).FirstOrDefaultAsync();
        var color = await db.RibbonColors.Where(c => c.IsActive && c.Slug == r.Color)
            .Select(c => (decimal?)c.PriceModifier).FirstOrDefaultAsync();
        if (material is null || color is null) return (0, OptionUnavailable);

        var hasSecondaryText = !string.IsNullOrWhiteSpace(r.School)
            || !string.IsNullOrWhiteSpace(names?.Groups.FirstOrDefault()?.ClassName)
            || CountNames(names) > 0;

        return (RibbonBase + material.Value + color.Value
            + (hasSecondaryText ? RibbonSecondaryTextExtra : 0)
            + (r.PrintType == "3d" ? Ribbon3dPrintExtra : 0), null);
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

    private static int CountNames(NamesData? data) =>
        data?.Groups.Sum(g => g.Names.Split('\n').Count(n => !string.IsNullOrWhiteSpace(n))) ?? 0;
}
