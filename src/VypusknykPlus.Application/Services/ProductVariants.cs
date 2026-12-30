using VypusknykPlus.Application.DTOs.Products;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

/// <summary>Separate products that a buyer sees as one with a choice. They share Product.VariantGroup</summary>
public static class ProductVariants
{
    // In this order a buyer chooses. Other characteristics only follow these («Для кого» follows «Напис»)
    private static readonly string[] Choices = ["Напис", "Колір", "Матеріал", "Колір напису", "Розмір"];

    public static List<ProductVariantResponse> Map(IReadOnlyCollection<Product> group, IImageService images)
    {
        var differ = Choices.Where(name => group.Select(p => ValueOf(p, name)?.ToLowerInvariant()).Distinct().Count() > 1).ToList();
        return
        [
            .. group.OrderBy(p => p.Id).Select(p => new ProductVariantResponse
            {
                Id = p.Id, Name = p.Name, Color = p.Color, Availability = p.Availability, ImageUrl = images.GetPublicUrl(p.ImageKey), IsDeleted = p.IsDeleted,
                Values = differ.Where(name => ValueOf(p, name) is not null).ToDictionary(name => name, name => ValueOf(p, name)!),
            }),
        ];
    }

    private static string? ValueOf(Product product, string name) =>
        product.Attributes.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
}
