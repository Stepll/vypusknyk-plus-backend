namespace VypusknykPlus.Application.Entities;

public class ProductImage
{
    public long Id { get; set; }
    public long ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public string ImageKey { get; set; } = string.Empty;
    public bool IsPreview { get; set; }
    /// <summary>The link or the name of the file from the Excel table it came with</summary>
    public string? Source { get; set; }
    public DateTime CreatedAt { get; set; }
}
