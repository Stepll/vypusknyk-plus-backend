namespace VypusknykPlus.Application.Services.Corel;

/// <summary>
/// The font a ribbon of the constructor is printed with. The site shows free fonts, because most fonts of the workshop may not be
/// put on a site. In the file the ribbon gets the font of the workshop that the free one stands for
/// </summary>
public sealed record WorkshopFont(string Name, bool Italic, bool Bold, bool SmallBold)
{
    /// <summary>The font of names, classes and schools. Capitals of a main font may be too rich for them</summary>
    public string SmallName { get; init; } = Name;
    /// <summary>How much bigger the main text is to look like on the site</summary>
    public double Scale { get; init; } = 1;

    /// <summary>Copyist has no Ukrainian letters and no №, its «ґ» is another sign</summary>
    private const string NotInCopyist = "ЄІЇҐєіїґ№";

    public static WorkshopFont For(string family, string text) => family switch
    {
        "Georgia" or "Times New Roman" or "Arial" => new(family, true, true, false),
        "EB Garamond" => new("Palatino Linotype", true, true, false),
        "Old Standard TT" => new("Clarendon Cn BT (Rus by me)", false, true, true), // the workshop has only the bold one
        "Vypusk Script" => new("ArtScript", false, false, false),
        "Vypusk Script Bold" or "Lobster" => new("Country Western Script Black", false, false, false),
        "Vypusk Swash" when text.IndexOfAny(NotInCopyist.ToCharArray()) < 0 => new("Copyist", false, false, false) { SmallName = "ArtScript", Scale = 1.38 },
        "Vypusk Swash" => new("ArtScript", false, false, false),
        "Cormorant Infant" => new("Gabriola", false, false, false),
        _ => new(family, false, false, false), // a script font already is as it should be
    };

    public CdrFont Main(double size) => new(Name, size * Scale, Bold, Italic);
    public CdrFont Small(double size) => new(SmallName, size, SmallBold, Italic);
}
