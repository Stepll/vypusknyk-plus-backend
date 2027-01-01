namespace VypusknykPlus.Application.Entities;

public class Product
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public long CategoryId { get; set; }
    public long? SubcategoryId { get; set; }
    public string? Color { get; set; }
    public decimal Price { get; set; }
    public int MinOrder { get; set; } = 1;
    public bool Popular { get; set; }
    public bool IsNew { get; set; }
    public string Description { get; set; } = string.Empty;
    public string[] Tags { get; set; } = [];
    public List<ProductAttribute> Attributes { get; set; } = [];
    public string? ImageKey { get; set; }
    /// <summary>The catalog shows it as a card for the whole row, for ribbons</summary>
    public bool PreviewWide { get; set; }
    /// <summary>The part of the main photo for the catalog. Another main photo clears it</summary>
    public PreviewCrop? PreviewCrop { get; set; }
    /// <summary>The shop's own code of the product</summary>
    public string? Sku { get; set; }
    /// <summary>One of ProductAvailability</summary>
    public string Availability { get; set; } = ProductAvailability.MadeToOrder;
    /// <summary>Products with the same text here are variants of each other</summary>
    public string? VariantGroup { get; set; }
    // One packed piece, for waybills
    public int? WeightGrams { get; set; }
    public decimal? PackageLengthCm { get; set; }
    public decimal? PackageWidthCm { get; set; }
    public decimal? PackageHeightCm { get; set; }
    /// <summary>What to print it from when the order has no names</summary>
    public long? CorelTemplateId { get; set; }
    /// <summary>The same for ribbons with names: the inscription stands lower there</summary>
    public long? CorelNamedTemplateId { get; set; }

    public ProductCategory Category { get; set; } = null!;
    public ProductSubcategory? Subcategory { get; set; }
    public ICollection<ProductImage> Images { get; set; } = [];

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    /// <summary>Hidden from the shop</summary>
    public bool IsDeleted { get; set; }
    /// <summary>Also gone from the lists of the admin panel. Always together with IsDeleted, so the shop needs to check only that</summary>
    public bool IsRemoved { get; set; }
}
