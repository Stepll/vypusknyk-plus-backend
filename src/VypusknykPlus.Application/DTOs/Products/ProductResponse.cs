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
    /// <summary>Whether names can be printed on it</summary>
    public bool TakesNames { get; set; }
}
