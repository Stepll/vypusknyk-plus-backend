namespace VypusknykPlus.Application.Services.Corel;

/// <summary>
/// The font a ribbon of the constructor is printed with. The site shows free fonts, because most fonts of the workshop may not be
/// put on a site. In the file the ribbon gets the font of the workshop that the free one stands for
/// </summary>
public sealed record WorkshopFont(string Name, bool Italic, bool Bold, bool SmallBold)
{
    public static WorkshopFont For(string family) => family switch
    {
        "Georgia" or "Times New Roman" or "Arial" => new(family, true, true, false),
        "EB Garamond" => new("Palatino Linotype", true, true, false),
        "Old Standard TT" => new("Clarendon Cn BT (Rus by me)", false, true, true), // the workshop has only the bold one
        "Vypusk Script" => new("ArtScript", false, false, false),
        "Vypusk Script Bold" or "Lobster" => new("Country Western Script Black", false, false, false),
        "Cormorant Infant" => new("Gabriola", false, false, false),
        _ => new(family, false, false, false), // a script font already is as it should be
    };

    public CdrFont Main(double size) => new(Name, size, Bold, Italic);
    public CdrFont Small(double size) => new(Name, size, SmallBold, Italic);
}
