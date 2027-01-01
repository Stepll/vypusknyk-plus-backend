using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.DTOs.Products;

public class ProductResponse
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public long? SubcategoryId { get; set; }
    public string? SubcategoryName { get; set; }
    public string? Color { get; set; }
    public decimal Price { get; set; }
    public int MinOrder { get; set; }
    public bool Popular { get; set; }
    public bool IsNew { get; set; }
    public string Description { get; set; } = string.Empty;
    public string[] Tags { get; set; } = [];
    public List<ProductAttribute> Attributes { get; set; } = [];
    public string? ImageUrl { get; set; }
    /// <summary>A card for the whole row of the catalog instead of a usual tile</summary>
    public bool PreviewWide { get; set; }
    /// <summary>The part of the main photo to show in lists, null is the whole photo</summary>
    public PreviewCrop? PreviewCrop { get; set; }
    /// <summary>All photos, the main one first. Only for one product, lists do not have them</summary>
    public List<string>? Images { get; set; }
    public string? Sku { get; set; }
    /// <summary>in_stock, made_to_order or out_of_stock. The last one can't be ordered</summary>
    public string Availability { get; set; } = string.Empty;
    /// <summary>What a buyer can switch to, with this product among them. Only for one product, lists do not have them</summary>
    public List<ProductVariantResponse>? Variants { get; set; }
    /// <summary>How many variants there are with this one. Only in lists where one product stands for all of them</summary>
    public int? VariantCount { get; set; }
    /// <summary>Colours of these variants, slugs of <see cref="Services.ProductColors"/>. Empty when a buyer chooses not the colour but a picture</summary>
    public List<string>? VariantColors { get; set; }
    /// <summary>The lowest price among these variants, without those out of stock</summary>
    public decimal? VariantPriceFrom { get; set; }
    /// <summary>The other variants that a card shows in turn. Only in lists where one product stands for all of them</summary>
    public List<VariantPreview>? VariantPreviews { get; set; }
    /// <summary>Whether names can be printed on it</summary>
    public bool TakesNames { get; set; }
}

/// <summary>What changes on a card of the catalog when it shows another variant</summary>
public sealed record VariantPreview(long Id, string Name, string Description, string? Color, string? ImageUrl, bool PreviewWide, PreviewCrop? PreviewCrop);
