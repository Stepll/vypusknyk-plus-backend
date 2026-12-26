using System.Globalization;

namespace VypusknykPlus.Application.Services;

/// <summary>Prices of one ribbon when the line has at least <paramref name="From"/> of them.</summary>
public record PriceTier(int From, decimal Plain, decimal Named);

/// <summary>Ribbon prices from the "prices" settings. The shop has the same rules in ribbonPrice.ts, change them together.</summary>
public class RibbonPrices(IReadOnlyDictionary<string, string> settings)
{
    public static readonly IReadOnlyDictionary<string, decimal> Defaults = new Dictionary<string, decimal>
    {
        ["price_ribbon"] = 60,
        ["price_ribbon_3d"] = 65,
        ["price_ribbon_extra_text"] = 20,
        ["price_ribbon_named"] = 100,
        ["price_ribbon_named_bulk"] = 80,
        ["price_ribbon_named_bulk_from"] = 20,
        ["price_satin"] = 90,
        ["price_satin_bulk"] = 70,
        ["price_satin_bulk_from"] = 20,
        ["price_satin_named"] = 175,
        ["price_satin_named_bulk"] = 125,
        ["price_satin_named_bulk_from"] = 10,
    };

    private decimal Get(string key) =>
        settings.TryGetValue(key, out var v) && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : Defaults[key];

    public List<PriceTier> Designed(bool satin, bool raised, bool extraText, decimal modifiers) =>
        satin
            ? Tiers(Get("price_satin"), true, modifiers, (int)Get("price_satin_bulk_from"), Get("price_satin_bulk"))
            : Tiers(Get(raised ? "price_ribbon_3d" : "price_ribbon") + (extraText ? Get("price_ribbon_extra_text") : 0), false, modifiers);

    /// <summary>A ready ribbon from the catalogue: its own price without a name, the common one with a name.</summary>
    public List<PriceTier> Ready(string name, decimal price) =>
        Tiers(price, name.Contains("сатин", StringComparison.OrdinalIgnoreCase), 0);

    private List<PriceTier> Tiers(decimal plain, bool satin, decimal modifiers, int plainFrom = 1, decimal? plainBulk = null)
    {
        var key = satin ? "price_satin_named" : "price_ribbon_named";
        var (named, namedBulk, namedFrom) = (Get(key), Get(key + "_bulk"), (int)Get(key + "_bulk_from"));
        return new[] { 1, plainFrom, namedFrom }.Where(f => f >= 1).Distinct().Order().Select(from =>
        {
            var withName = from >= namedFrom ? namedBulk : named;
            var without = plainBulk is { } bulk && from >= plainFrom ? bulk : plain;
            // A ribbon without a name never costs more than the same one with it
            return new PriceTier(from, Math.Min(without, withName) + modifiers, withName + modifiers);
        }).ToList();
    }

    public static PriceTier For(IReadOnlyList<PriceTier> tiers, int qty) => tiers.Last(t => t.From == 1 || t.From <= qty);
}
