using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace VypusknykPlus.Application.Services;

/// <summary>
/// Emblems are inserted into the page as markup, so only drawing elements may stay:
/// no scripts, event handlers, links to other sites or embedded documents.
/// </summary>
public static partial class SvgCleaner
{
    private const string Svg = "http://www.w3.org/2000/svg";
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    private static readonly HashSet<string> Elements =
    [
        "svg", "g", "defs", "symbol", "use", "title", "desc", "style", "path", "rect", "circle", "ellipse", "line", "polyline", "polygon",
        "text", "tspan", "textPath", "linearGradient", "radialGradient", "stop", "clipPath", "mask", "pattern", "marker", "switch",
    ];

    public static string Clean(Stream stream)
    {
        XDocument source;
        try
        {
            // Corel and Illustrator write a DOCTYPE: skip it, never load anything it points to
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 4_000_000 });
            source = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            throw new ArgumentException("Файл SVG пошкоджений або має непідтримуваний формат. Збережіть його як звичайний SVG");
        }

        var root = source.Root!;
        if (root.Name.LocalName != "svg" || root.Name.NamespaceName is not (Svg or ""))
            throw new ArgumentException("Це не SVG-файл");

        var clean = CleanElement(root, 0)!;
        if (!clean.Descendants().Any(e => e.Name.LocalName is "path" or "rect" or "circle" or "ellipse" or "line" or "polyline" or "polygon" or "text" or "use"))
            throw new ArgumentException("У файлі немає векторного малюнка. Емблема має бути в кривих, не картинкою");
        return clean.ToString(SaveOptions.DisableFormatting);
    }

    private static XElement? CleanElement(XElement e, int depth)
    {
        var name = e.Name.LocalName;
        if (depth > 200 || e.Name.NamespaceName is not (Svg or "") || !Elements.Contains(name)) return null;

        if (name == "style") return IsSafeCss(e.Value) ? new XElement(XName.Get(name, Svg), e.Value) : null;

        var result = new XElement(XName.Get(name, Svg));
        foreach (var a in e.Attributes())
        {
            if (a.IsNamespaceDeclaration) continue;
            var local = a.Name.LocalName;
            if (local.StartsWith("on", StringComparison.OrdinalIgnoreCase)) continue;
            if (local == "href")
            {
                if (a.Name.Namespace == XNamespace.None || a.Name.Namespace == XLink)
                    if (InnerLink().IsMatch(a.Value)) result.SetAttributeValue("href", a.Value);
                continue;
            }
            // Editors' own attributes (inkscape:, sodipodi:, xml:) are not needed for drawing
            if (a.Name.Namespace != XNamespace.None || !IsSafeCss(a.Value)) continue;
            result.SetAttributeValue(local, a.Value);
        }
        foreach (var node in e.Nodes())
        {
            if (node is XElement child) result.Add(CleanElement(child, depth + 1));
            else if (node is XText text && (name is "text" or "tspan" or "textPath" or "title" or "desc")) result.Add(new XText(text.Value));
        }
        return result;
    }

    /// <summary>No imports, no addresses except #parts of the same file, no escapes that could hide them.</summary>
    private static bool IsSafeCss(string value) =>
        !Dangerous().IsMatch(value) && UrlStart().Matches(value).All(m => InnerUrl().IsMatch(value[m.Index..]));

    [GeneratedRegex(@"^#[\w\-.:]+$")] private static partial Regex InnerLink();
    [GeneratedRegex(@"url\s*\(", RegexOptions.IgnoreCase)] private static partial Regex UrlStart();
    [GeneratedRegex(@"^url\s*\(\s*['""]?#[\w\-.:]+['""]?\s*\)", RegexOptions.IgnoreCase)] private static partial Regex InnerUrl();
    [GeneratedRegex(@"@import|expression\s*\(|javascript:|data:|image-set|</|\\|/\*", RegexOptions.IgnoreCase)] private static partial Regex Dangerous();
}
