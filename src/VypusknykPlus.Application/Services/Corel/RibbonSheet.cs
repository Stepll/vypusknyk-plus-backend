using System.Text.RegularExpressions;

namespace VypusknykPlus.Application.Services.Corel;

/// <summary>What is printed on one ribbon besides the inscription itself</summary>
public sealed record RibbonPrint(string Name, string Class, string School)
{
    /// <summary>A ribbon for every name, in the order of the list. Ribbons without names are all the same, so there is one of them</summary>
    public static List<RibbonPrint> Of(IEnumerable<(string Class, string Names)> classes, string? school, int quantity)
    {
        school = (school ?? "").Trim();
        var groups = classes.Select(g => (Class: g.Class.Trim(), Names: g.Names.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))).ToList();
        var result = groups.SelectMany(g => (g.Names.Length > 0 ? g.Names : g.Class != "" ? [""] : []).Select(n => new RibbonPrint(n, g.Class, school))).ToList();
        if (result.Count == 0 || result.Count < quantity && result.All(r => r.Name != "")) result.Add(new("", groups.Count == 1 ? groups[0].Class : "", school));
        return result;
    }
}

/// <summary>Where a template keeps the texts that differ from ribbon to ribbon. Null when it has no such text</summary>
public sealed record RibbonFields(long? Name, long? Class, long? School);

/// <summary>A ribbon made in the constructor. The font is the first family of the CSS list, the emblems are SVG files</summary>
public sealed record RibbonDesign(string MainText, string Font, string LeftEmblem, string? RightEmblem, bool Is3D = false);

/// <summary>Files for printing: ribbons lie one under another from the top left corner of the page, as large as they are in life</summary>
public static class RibbonSheet
{
    private const double Left = -105, Top = 148.5; // the corner of an A4 page, its middle is the zero point
    private const double Gap = 3, TextGap = 8;     // the nearest a text comes to a picture and to another text
    private const double RibbonHeight = 100;       // as on the site: 10 cm
    private const double Step = 120;               // from ribbon to ribbon, as in the files of the workshop
    private const int InColumn = 100;              // Corel has no place lower than 22 m, so then comes another column
    private const int MaxShapes = 300_000;         // takes a gigabyte of memory, and Corel would hardly open more

    public static void FromTemplate(CdrFile file, IReadOnlyCollection<long> objects, RibbonFields fields, IReadOnlyList<RibbonPrint> ribbons, Stream result)
    {
        var page = new CdrPage(file);
        var source = page.Objects.Where(o => objects.Contains(o.Id)).ToList();
        if (source.Count == 0) throw new ArgumentException("У файлі Corel немає об'єктів цього шаблону. Виберіть їх знову");
        var shapes = source.Sum(o => o.Leaves.Count());
        if (shapes * (long)ribbons.Count > MaxShapes)
            throw new ArgumentException($"Файл вийде завеликий: {ribbons.Count} стрічок по {shapes} дрібних фігур. Перетворіть малюнок шаблону в Corel на растрове зображення й замініть файл");
        var box = CdrBox.Around(source.Select(o => o.Box));
        var numbers = new CdrNumbers(file);
        var maker = new CdrMaker(file, numbers);

        var ready = new List<CdrObject>();
        var (left, top) = (Left, Top);
        foreach (var (print, i) in ribbons.Select((r, i) => (r, i)))
        {
            if (i > 0 && i % InColumn == 0) (left, top) = (left + box.Width + 100, Top);
            var copies = new Dictionary<long, CdrObject>();
            var ribbon = numbers.Copy(source, copies);
            Write(ribbon, copies, fields, print, box, maker);
            var size = CdrBox.Around(ribbon.Select(o => o.Box));
            foreach (var o in ribbon) o.Move(left - size.Left, top - size.Top);
            top -= Math.Max(Step, size.Height + 15);
            ready.AddRange(ribbon);
        }
        page.Replace(ready);
        file.Save(result);
    }

    private static void Write(List<CdrObject> ribbon, Dictionary<long, CdrObject> copies, RibbonFields fields, RibbonPrint print, CdrBox box, CdrMaker maker)
    {
        // The workshop prints «11-Б клас», and people often write just «11-Б»
        if (Regex.IsMatch(print.Class, @"^\d{1,2}\s*[-–—]?\s*\p{L}?$")) print = print with { Class = print.Class + " клас" };
        // The class goes before the school: the school takes what is left of their line
        foreach (var (field, value) in new[] { (fields.Name, print.Name), (fields.Class, print.Class), (fields.School, print.School) })
        {
            if (field is null || !copies.TryGetValue(field.Value, out var text)) continue;
            if (value == "") Remove(ribbon, text);
            else Fit(ribbon, text, value, box);
        }

        // The template has no place for it: above and below the inscription nothing gets covered
        var added = new List<CdrObject>();
        if (fields.Name is null && print.Name != "") Add(print.Name, 0.44, box.Top + 7);
        var below = box.Bottom - 15;
        if (fields.Class is null && print.Class != "") Add(print.Class, 0.28, below);
        if (fields.School is null && print.School != "") Add(print.School, 0.6, below);
        ribbon.AddRange(added);

        void Add(string value, double place, double baseline)
        {
            var size = Math.Min(17, box.Width * (place == 0.44 ? 0.8 : 0.55) / FontWidths.Of(value, "Georgia", true));
            added.Add(maker.Text(value, new("Georgia", size, true), box.Left + box.Width * place, baseline));
        }
    }

    /// <summary>Writes the text where the sample was. When it doesn't fit between its neighbours it moves, and then gets smaller</summary>
    private static void Fit(List<CdrObject> ribbon, CdrObject text, string value, CdrBox ribbonBox)
    {
        var (sample, old) = (text.Box, text.Text!);
        var width = FontWidths.Instead(value, old.Value, sample.Width);
        double left = ribbonBox.Left, right = ribbonBox.Right;
        foreach (var part in ribbon.SelectMany(o => o.Leaves).Where(o => o.Id != text.Id))
        {
            var (other, gap) = (part.Box, part.Text is null ? Gap : TextGap);
            if (other.Top < sample.Bottom || other.Bottom > sample.Top) continue;
            if (other.Right <= sample.Left + Gap) left = Math.Max(left, other.Right + gap);
            else if (other.Left >= sample.Right - Gap) right = Math.Min(right, other.Left - gap);
            else if (part.Text is { } main && other.Left < sample.Left) left = Math.Max(left, Math.Min(sample.Left, Beside(main.Value, other, sample.CenterY < part.Matrix.Y / 10_000)));
        }
        var scale = Math.Clamp((right - left) / width, 0.5, 1);
        width *= scale;
        var center = width >= right - left ? (left + right) / 2 : Math.Clamp(sample.CenterX, left + width / 2, right - width / 2);
        text.SetText(value, center - width / 2, width, scale);
    }

    /// <summary>
    /// How far to the left a text may go above or under the inscription. Above it there is the capital letter, in script fonts
    /// a wide one. Under it there are tails like the one of «у», and the sample has already been put past them
    /// </summary>
    private static double Beside(string inscription, CdrBox box, bool under)
    {
        const double swash = 1.6;
        inscription = inscription.Trim();
        return under || inscription == "" ? box.Right : box.Left + box.Width * swash * FontWidths.Of(inscription[..1], "") / FontWidths.Of(inscription, "") + Gap;
    }

    private static void Remove(List<CdrObject> ribbon, CdrObject target)
    {
        if (ribbon.RemoveAll(o => o.Id == target.Id) > 0) return;
        foreach (var group in ribbon.Where(o => o.IsGroup))
            foreach (var chunk in group.Chunk.All()) chunk.Children.Remove(target.Chunk);
    }

    /// <summary>Draws the ribbon as the constructor shows it: the numbers are the ones of ribbonLayout.ts in the shop, where a ribbon is 140 high</summary>
    public static void FromDesign(RibbonDesign design, IReadOnlyList<RibbonPrint> ribbons, Stream result)
    {
        const double unit = RibbonHeight / 140, emblemGap = 14;
        var (leftWidth, leftHeight) = design.Is3D ? (94 * 1.7, 62 * 1.7) : (48 * 1.7, 52 * 1.7);
        var (rightWidth, rightHeight) = design.Is3D ? (90.5 * 1.7, 65 * 1.7) : (leftWidth, leftHeight);
        var file = CdrFile.Blank();
        var page = new CdrPage(file);
        var maker = new CdrMaker(file, new(file));
        // Only these fonts have letters drawn bold and slanting, a script font already is as it should be
        var plain = design.Font is not ("Georgia" or "Times New Roman" or "Arial");
        var main = new CdrFont(design.Font, 78 * unit, !plain, !plain);

        var textWidth = FontWidths.Of(design.MainText, design.Font, !plain) * 78;
        var textLeft = leftWidth + emblemGap;
        var before = SvgShapes.Read(design.LeftEmblem, leftWidth, leftHeight);
        var after = design.RightEmblem is null ? [] : SvgShapes.Read(design.RightEmblem, rightWidth, rightHeight);

        var ready = new List<CdrObject>();
        for (var i = 0; i < ribbons.Count; i++)
        {
            var print = ribbons[i];
            var top = Top - i % InColumn * Step;
            var left = Left + i / InColumn * ((textLeft * 2 + textWidth) * unit + 100);
            (double, double) Place(double x, double y) => (left + x * unit, top - y * unit);

            // An SVG begins with what lies at the bottom, Corel with what lies on top
            var right = textLeft + textWidth + emblemGap;
            var white = design.Is3D ? 25 : 0;
            ready.AddRange(Enumerable.Reverse(before).Select(p => maker.Curve(p.Transform((x, y) => Place(x, y + (140 - leftHeight) / 2)), white)));
            ready.AddRange(Enumerable.Reverse(after).Select(p => maker.Curve(p.Transform((x, y) => Place(design.Is3D ? right + x : right + rightWidth - x, y + (140 - rightHeight) / 2)), white)));
            Text(design.MainText, main, textLeft + textWidth / 2, print.Name == "" ? 96 : 100);
            Small(print.Name, 24, textWidth * 0.365, 38, Math.Min(textWidth * 0.73, textWidth));
            Small(print.Class, 24, textWidth * 0.14, 126, textWidth * 0.28);

            // The school takes the rest of the bottom line
            var start = textWidth * (print.Class == "" ? 0.02 : 0.31);
            var school = Math.Min(24, (textWidth - start) / Math.Max(Width(print.School), 0.1));
            Small(print.School, school, Math.Max(textWidth * 0.55, start + Width(print.School) * school / 2), 126, textWidth - start);

            void Small(string value, double size, double center, double y, double room)
            {
                if (value != "") Text(value, new(design.Font, Math.Min(size, room / Width(value)) * unit, false, !plain), textLeft + center, y);
            }
            void Text(string value, CdrFont font, double center, double y)
            {
                var (x, baseline) = Place(center, y);
                ready.Add(maker.Text(value, font, x, baseline));
            }
        }
        page.Replace(ready);
        file.Save(result);

        double Width(string text) => FontWidths.Of(text, design.Font);
    }
}
