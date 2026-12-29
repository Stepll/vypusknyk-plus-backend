namespace VypusknykPlus.Application.Services;

/// <summary>Colours by which the shop filters ribbons and draws those that have no photo</summary>
public static class ProductColors
{
    private static readonly (string Slug, string Name)[] All =
    [
        ("coral", "Корал"), ("blue-yellow", "Синьо-жовтий"), ("white", "Білий"), ("gold", "Золотий"),
        ("red", "Червоний"), ("green", "Зелений"), ("purple", "Фіолетовий"), ("black", "Чорний"),
    ];

    public static IEnumerable<string> Names => All.Select(c => c.Name);

    public static string NameOf(string? slug) => All.FirstOrDefault(c => c.Slug == slug).Name ?? slug ?? "";

    public static string? SlugOf(string name) => All.FirstOrDefault(c =>
        c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || c.Slug.Equals(name, StringComparison.OrdinalIgnoreCase)).Slug;
}
