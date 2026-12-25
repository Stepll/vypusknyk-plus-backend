using System.Text;
using System.Text.RegularExpressions;

namespace VypusknykPlus.Application.Services;

/// <summary>Cleans what a customer typed: Nova Poshta refuses a city search with a single unexpected character.</summary>
public static partial class NovaPoshtaSearch
{
    private const int MaxLength = 60;
    // Latin letters that look the same as Cyrillic ones
    private const string Latin = "aceiopxykhbmt";
    private const string Cyrillic = "асеіорхукнвмт";

    /// <summary>An empty result means there is nothing to search for, e.g. the name is typed in Latin.</summary>
    public static string City(string? text)
    {
        text = Common(text);
        if (AnyCyrillic().IsMatch(text))
            text = string.Concat(text.Select(c => Latin.IndexOf(c) is var i and >= 0 ? Cyrillic[i] : c));
        else if (AnyLatin().IsMatch(text))
            return "";
        return Spaces().Replace(NotAllowed().Replace(text, " "), " ").Trim();
    }

    public static string Warehouse(string? text) => Common(text);

    private static string Common(string? text)
    {
        // Text copied on a Mac may hold "ї" as two characters
        text = (text ?? "").Trim().ToLowerInvariant().Normalize(NormalizationForm.FormC);
        text = Apostrophes().Replace(text, "'");
        return text.Length > MaxLength ? text[..MaxLength] : text;
    }

    [GeneratedRegex("[’‘ʼ`´′]")]
    private static partial Regex Apostrophes();

    [GeneratedRegex("[а-яіїєґё]")]
    private static partial Regex AnyCyrillic();

    [GeneratedRegex("[a-z]")]
    private static partial Regex AnyLatin();

    [GeneratedRegex(@"[^а-яіїєґё0-9'\-.,() ]")]
    private static partial Regex NotAllowed();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
