using System.Text.Json;

namespace VypusknykPlus.Application.Services.Corel;

/// <summary>
/// How wide a text comes out. The widths of letters of the constructor's fonts are in font-widths.json, in 1/1000 of the font size:
/// Corel places the text itself, this is only to know whether a long name fits and where the emblem goes
/// </summary>
public static class FontWidths
{
    private sealed record Table(string Chars, Dictionary<string, int[]> Fonts);

    private static readonly Table Widths = Load();

    private static Table Load()
    {
        using var stream = typeof(FontWidths).Assembly.GetManifestResourceStream("font-widths.json")!;
        return JsonSerializer.Deserialize<Table>(stream, JsonSerializerOptions.Web)!;
    }

    /// <summary>The width in font sizes. A font that is not in the table is taken for Georgia</summary>
    public static double Of(string text, string font, bool bold = false)
    {
        var widths = Widths.Fonts.GetValueOrDefault(font + (bold ? " Bold Italic" : " Italic"))
            ?? Widths.Fonts.GetValueOrDefault(font) ?? Widths.Fonts["Georgia Italic"];
        return text.Sum(c => Widths.Chars.IndexOf(c) is >= 0 and var i ? widths[i] : 550) / 1000.0;
    }

    /// <summary>The same place of a template with another text: the font may be any, but its own text shows how wide it is</summary>
    public static double Instead(string text, string old, double oldWidth) => oldWidth * Of(text, "") / Math.Max(Of(old, ""), 0.1);
}
