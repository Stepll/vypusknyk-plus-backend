namespace VypusknykPlus.Application.Services;

/// <summary>Colours by which the shop filters ribbons and draws those that have no photo. The shop has the same list in Catalog.tsx</summary>
public static class ProductColors
{
    private static readonly (string Slug, string Name)[] All =
    [
        ("coral", "Корал"), ("blue-yellow", "Синьо-жовтий"), ("blue", "Синій"), ("light-blue", "Блакитний"),
        ("white", "Білий"), ("ivory", "Айворі"), ("gold", "Золотий"), ("silver", "Срібний"), ("beige", "Бежевий"),
        ("red", "Червоний"), ("burgundy", "Бордовий"), ("pink", "Рожевий"), ("purple", "Фіолетовий"),
        ("green", "Зелений"), ("black", "Чорний"),
    ];

    public static IEnumerable<string> Names => All.Select(c => c.Name);

    public static string NameOf(string? slug) => All.FirstOrDefault(c => c.Slug == slug).Name ?? slug ?? "";

    public static string? SlugOf(string name) => All.FirstOrDefault(c =>
        c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || c.Slug.Equals(name, StringComparison.OrdinalIgnoreCase)).Slug;
}
