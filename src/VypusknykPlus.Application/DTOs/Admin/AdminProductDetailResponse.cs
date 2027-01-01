using VypusknykPlus.Application.DTOs.Products;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.DTOs.Admin;

public class AdminProductDetailResponse
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public int MinOrder { get; set; }
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public long? SubcategoryId { get; set; }
    public string? SubcategoryName { get; set; }
    public string? Color { get; set; }
    public string[] Tags { get; set; } = [];
    public List<ProductAttribute> Attributes { get; set; } = [];
    public bool Popular { get; set; }
    public bool IsNew { get; set; }
    public string? ImageUrl { get; set; }
    public bool PreviewWide { get; set; }
    public PreviewCrop? PreviewCrop { get; set; }
    public bool IsDeleted { get; set; }
    public bool IsRemoved { get; set; }
    public string? Sku { get; set; }
    public string Availability { get; set; } = string.Empty;
    public string? VariantGroup { get; set; }
    /// <summary>All products of the group with this one, empty without a group</summary>
    public List<ProductVariantResponse> Variants { get; set; } = [];
    public ProductPackage Package { get; set; } = new();
    public long? CorelTemplateId { get; set; }
    public long? CorelNamedTemplateId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<ProductImageResponse> Images { get; set; } = [];
}
