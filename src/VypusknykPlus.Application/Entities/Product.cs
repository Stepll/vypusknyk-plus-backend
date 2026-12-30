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

    public ProductCategory Category { get; set; } = null!;
    public ProductSubcategory? Subcategory { get; set; }
    public ICollection<ProductImage> Images { get; set; } = [];

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public bool IsDeleted { get; set; }
}
