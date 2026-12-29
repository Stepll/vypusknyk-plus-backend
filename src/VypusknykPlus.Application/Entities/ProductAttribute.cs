namespace VypusknykPlus.Application.Entities;

/// <summary>One characteristic of a product, for example «Ширина»: «10 см»</summary>
public record ProductAttribute(string Name, string Value)
{
    public const int MaxCount = 40;
    public const int MaxNameLength = 60;
    public const int MaxValueLength = 300;

    // The history of changes shows it like this
    public override string ToString() => $"{Name}: {Value}";

    /// <summary>Removes empty rows and extra spaces, refuses what cannot be saved</summary>
    public static List<ProductAttribute> Clean(IEnumerable<ProductAttribute?> attributes)
    {
        var clean = attributes.OfType<ProductAttribute>()
            .Select(a => new ProductAttribute(OneLine(a.Name), OneLine(a.Value)))
            .Where(a => a.Value.Length > 0).ToList();

        if (clean.Count > MaxCount) throw new ArgumentException($"Характеристик може бути до {MaxCount}");
        foreach (var a in clean)
        {
            if (a.Name.Length == 0) throw new ArgumentException($"Вкажіть назву характеристики зі значенням «{a.Value}»");
            if (a.Name.Length > MaxNameLength) throw new ArgumentException($"Назва характеристики «{a.Name[..30]}…» довша за {MaxNameLength} символів");
            if (a.Value.Length > MaxValueLength) throw new ArgumentException($"Характеристика «{a.Name}» довша за {MaxValueLength} символів");
        }
        if (clean.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new ArgumentException($"Характеристика «{twice.Key}» вказана двічі");
        return clean;
    }

    private static string OneLine(string? text) =>
        string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
