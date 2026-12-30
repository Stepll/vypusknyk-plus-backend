using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.DTOs.Admin;

public class SaveProductRequest
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int MinOrder { get; set; } = 1;
    public long CategoryId { get; set; }
    public long? SubcategoryId { get; set; }
    public string? Color { get; set; }
    public string[] Tags { get; set; } = [];
    /// <summary>null leaves the saved characteristics as they are</summary>
    public List<ProductAttribute>? Attributes { get; set; }
    public bool Popular { get; set; }
    public bool IsNew { get; set; }
    public bool IsDeleted { get; set; }
    /// <summary>Counts only with IsDeleted. Without a value a removed product stays removed</summary>
    public bool? IsRemoved { get; set; }
    // null leaves the saved value of these as it is, an empty text clears it
    public string? Sku { get; set; }
    /// <summary>One of ProductAvailability</summary>
    public string? Availability { get; set; }
    public string? VariantGroup { get; set; }
    public ProductPackage? Package { get; set; }
}
