namespace VypusknykPlus.Application.DTOs.Products;

public class ProductQueryParams
{
    /// <summary>Ids separated by a comma. A category is shown whole until some of its subcategories are chosen</summary>
    public string? Category { get; set; }
    public string? Subcategory { get; set; }
    /// <summary>Slugs of <see cref="Services.ProductColors"/> separated by a comma</summary>
    public string? Color { get; set; }
    public bool IsNew { get; set; }
    /// <summary>Only the first product of every category, for the home page</summary>
    public bool OnePerCategory { get; set; }
    public string? Sort { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 12;
}
