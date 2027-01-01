namespace VypusknykPlus.Application.Services.Corel;

/// <summary>Emblems that have no SVG file: the shop draws them itself, the same shapes are in EmblemShape (RibbonEditorPreview.tsx)</summary>
public static class RibbonEmblems
{
    private const string Star = "<path d=\"M24 3 L28 15H41L31 23L35 36L24 28L13 36L17 23L7 15H20Z\"/>";

    /// <summary>The key is the place of the emblem in the list (SortOrder)</summary>
    public static string Svg(int key) => "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 48 52\">" + key switch
    {
        0 => "<path d=\"M24 4C16 4 10 11 10 20v10l-4 6h36l-4-6V20C38 11 32 4 24 4z\"/><circle cx=\"24\" cy=\"42\" r=\"4\"/><path d=\"M20 4 Q24 1 28 4 Q24 6 20 4z\"/>",
        // The lines of the text are cut out, for a plotter and a foil press there is no other way to show them
        2 => "<path fill-rule=\"evenodd\" d=\"M11 4h26a3 3 0 0 1 3 3v32a3 3 0 0 1 -3 3h-26a3 3 0 0 1 -3 -3v-32a3 3 0 0 1 3 -3zM14 12h20v2.5h-20zM14 18h20v2.5h-20zM14 24h14v2.5h-14z\"/><circle cx=\"33\" cy=\"38\" r=\"5\"/>",
        3 => "<path d=\"M24 43C24 43 4 30 4 17C4 11 9 7 14 7C18 7 22 9.5 24 13C26 9.5 30 7 34 7C39 7 44 11 44 17C44 30 24 43 24 43Z\"/>",
        4 => "<path d=\"M24 46 L20 30C17 26 17 16 20 10C21.5 7 26.5 7 28 10C31 16 31 26 28 30Z\"/><path d=\"M19 10C18 6 21 2 24 2C27 2 30 6 29 10Z\"/>",
        1 or 5 => Star,
        _ => "",
    } + "</svg>";

    /// <summary>The 3D star stands on both sides even without files</summary>
    public static bool HasRight(int key) => key == 5;
}
