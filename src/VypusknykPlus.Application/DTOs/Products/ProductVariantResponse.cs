namespace VypusknykPlus.Application.DTOs.Products;

/// <summary>One of the products that a buyer chooses from on one page</summary>
public class ProductVariantResponse
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Color { get; set; }
    public string Availability { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
    public bool IsDeleted { get; set; }
    public bool IsRemoved { get; set; }
    /// <summary>Only the characteristics that differ inside the group, for example «Напис» and «Колір», in the order of choice</summary>
    public Dictionary<string, string> Values { get; set; } = [];
}
