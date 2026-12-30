using VypusknykPlus.Application.DTOs.Products;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

/// <summary>Separate products that a buyer sees as one with a choice. They share Product.VariantGroup</summary>
public static class ProductVariants
{
    // In this order a buyer chooses. Other characteristics only follow these («Для кого» follows «Напис»).
    // The picture of a badge goes before the colour, which is only the background of that picture.
    // «Варіант» is a name given by hand: one row of buttons for things that differ in several ways at once
    private static readonly string[] Choices =
        ["Варіант", "Напис", "Зображення", "Оздоблення", "Колір", "Матеріал", "Колір напису", "Розмір", "Особливості", "Емблема", "Ширина", "Довжина", "Діаметр"];
    private const string Color = "Колір";
    private const string Unknown = "Не вказано"; // without a value there would be nothing to click, and the catalog shows only one of the group

    public static List<ProductVariantResponse> Map(IReadOnlyCollection<Product> group, IImageService images)
    {
        var differ = Choices.Where(name => group.Select(p => Key(p, name)).Distinct().Count() > 1).ToList();
        return
        [
            .. group.OrderBy(p => p.Id).Select(p => new ProductVariantResponse
            {
                Id = p.Id, Name = p.Name, Color = p.Color, Availability = p.Availability, ImageUrl = images.GetPublicUrl(p.ImageKey), IsDeleted = p.IsDeleted, IsRemoved = p.IsRemoved,
                Values = differ.ToDictionary(name => name, name => ValueOf(p, name) ?? Unknown),
            }),
        ];
    }

    /// <summary>Whether a buyer chooses the colour itself, and not a picture or a decoration that has its own colour</summary>
    public static bool ChosenByColor(IReadOnlyCollection<Product> group)
    {
        var above = Choices.TakeWhile(name => name != Color).ToList();
        return group.GroupBy(p => string.Join('\n', above.Select(name => Key(p, name)))).Any(same => same.Select(p => Key(p, Color)).Distinct().Count() > 1);
    }

    private static string? Key(Product product, string name) => ValueOf(product, name)?.ToLowerInvariant();

    private static string? ValueOf(Product product, string name) =>
        product.Attributes.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
}
