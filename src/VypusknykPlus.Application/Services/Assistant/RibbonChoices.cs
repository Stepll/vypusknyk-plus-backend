using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Services.Assistant;

/// <param name="Key">What the order stores for an emblem instead of the slug.</param>
public record RibbonChoice(string Slug, string Name, decimal Extra = 0, int Key = 0);

/// <summary>Options of the ribbon constructor with its rules. The shop page has the same rules in RibbonConstructor.tsx.</summary>
public class RibbonChoices
{
    // The order also decides who gives way: a value chosen by default never contradicts the ones before it
    private static readonly (string Type, string Preferred)[] Fields =
    [
        ("printType", "foil"), ("material", "atlas"), ("color", "blue-yellow"), ("textColor", "white"), ("extraTextColor", "white"), ("font", "classic"), ("emblem", "bell"),
    ];

    private readonly Dictionary<string, List<RibbonChoice>> _choices = [];
    public List<ConstructorIncompatibility> Conflicts { get; init; } = [];
    public List<ConstructorForcedText> Forced { get; init; } = [];

    public void Add(string type, IEnumerable<RibbonChoice> choices) => _choices[type] = choices.ToList();

    public object Of(string type) => _choices[type].Select(c => new { slug = c.Slug, name = c.Name, extra_uah = c.Extra == 0 ? (decimal?)null : c.Extra });

    /// <summary>Checks what is asked for and fills the rest with values that fit.</summary>
    public RibbonCustomization Design(AssistantRibbon ribbon, string? school, List<string> notes)
    {
        var asked = new Dictionary<string, string?>
        {
            ["printType"] = ribbon.PrintType, ["material"] = ribbon.Material, ["color"] = ribbon.Color, ["textColor"] = ribbon.TextColor,
            ["extraTextColor"] = ribbon.ExtraTextColor, ["font"] = ribbon.Font, ["emblem"] = ribbon.Emblem,
        };
        var chosen = new Dictionary<string, RibbonChoice>();
        foreach (var (type, value) in asked.Where(a => !string.IsNullOrWhiteSpace(a.Value)))
            chosen[type] = _choices[type].Find(c => Same(c.Slug, value!) || Same(c.Name, value!))
                ?? throw new ArgumentException($"{ShopAssistant.Label(type)}: немає «{value!.Trim()}». Можна: {string.Join(", ", _choices[type].Select(c => $"{c.Slug} ({c.Name})"))}");

        if (Broken(chosen, warnings: false).FirstOrDefault() is { } broken) throw new ArgumentException(Explain(broken));

        foreach (var (type, preferred) in Fields.Where(f => !chosen.ContainsKey(f.Type)))
        {
            var fitting = _choices[type].OrderBy(c => c.Slug == preferred ? 0 : 1)
                .Where(c => !Broken(new(chosen) { [type] = c }, warnings: false).Any()).ToList();
            var choice = fitting.Find(c => !Broken(new(chosen) { [type] = c }, warnings: true).Any()) ?? fitting.FirstOrDefault()
                ?? throw new ArgumentException($"До обраних параметрів не підходить жоден варіант {ShopAssistant.Label(type)}. Змініть щось із них");
            chosen[type] = choice;
            notes.Add($"{ShopAssistant.Label(type)} не вказано, взято: {choice.Name}");
        }
        notes.AddRange(Broken(chosen, warnings: true).Select(Explain));

        var text = ribbon.MainText?.Trim() ?? "";
        if (text.Length == 0) throw new ArgumentException("Вкажіть основний напис main_text");
        foreach (var rule in Forced.Where(f => chosen.GetValueOrDefault(f.TriggerType) is { } c && c.Slug == f.TriggerSlug && f.Values.Count > 0))
        {
            var (field, value) = rule.TargetField == "school" ? ("school", school ?? "") : ("main_text", text);
            if (value.Length > 0 && rule.Values.All(v => v.Value != value))
                throw new ArgumentException($"{ShopAssistant.Label(rule.TriggerType)} = {rule.TriggerSlug}: для {field} є лише {string.Join(", ", rule.Values.Select(v => $"«{v.Value}»"))}");
        }

        return new RibbonCustomization
        {
            MainText = text, School = school ?? "", Comment = ribbon.Comment?.Trim() ?? "", DesignName = text,
            PrintType = chosen["printType"].Slug, Material = chosen["material"].Slug, Color = chosen["color"].Slug, TextColor = chosen["textColor"].Slug,
            ExtraTextColor = chosen["extraTextColor"].Slug, Font = chosen["font"].Slug, EmblemKey = chosen["emblem"].Key,
        };
    }

    private IEnumerable<ConstructorIncompatibility> Broken(Dictionary<string, RibbonChoice> chosen, bool warnings) => Conflicts.Where(r =>
        r.IsWarning == warnings && chosen.GetValueOrDefault(r.TypeA)?.Slug == r.SlugA
        && chosen.GetValueOrDefault(r.TypeB) is { } b && r.Targets.Any(t => t.SlugB == b.Slug));

    private static string Explain(ConstructorIncompatibility r) =>
        $"{ShopAssistant.Label(r.TypeA)} = {r.SlugA} {(r.IsWarning ? "погано поєднується" : "не поєднується")} з {ShopAssistant.Label(r.TypeB)}: {string.Join(", ", r.Targets.Select(t => t.SlugB))}"
        + (string.IsNullOrWhiteSpace(r.Message) ? "" : $" ({r.Message})");

    private static bool Same(string a, string b) => string.Equals(a, b.Trim(), StringComparison.OrdinalIgnoreCase);
}
