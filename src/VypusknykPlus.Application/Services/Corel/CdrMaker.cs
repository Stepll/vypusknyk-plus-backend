using System.Text.Json.Nodes;

namespace VypusknykPlus.Application.Services.Corel;

/// <summary>Font of a new text, the size in millimetres</summary>
public sealed record CdrFont(string Name, double Size, bool Bold = false, bool Italic = true);

/// <summary>Makes new objects for a file. Styles come from the samples in blank.cdr, everything else from an object of the file itself</summary>
public sealed class CdrMaker
{
    private static readonly Lazy<(JsonObject Own, JsonObject Paragraph, CdrChunk Curve)> Samples = new(() =>
    {
        var objects = new CdrPage(CdrFile.Blank()).Objects;
        var text = objects.First(o => o.Text is not null);
        return (text.Properties.StyleJson!, text.Text!.Style, objects.First(o => o.Properties.Kind == CdrObject.Curve).Chunk);
    });

    private readonly CdrNumbers _numbers;
    private readonly CdrObject? _text;

    public CdrMaker(CdrFile file, CdrNumbers numbers)
    {
        _numbers = numbers;
        _text = new CdrPage(file).Objects.SelectMany(o => o.Leaves).FirstOrDefault(o => o.Properties.Kind == CdrObject.ArtisticText && o.Text is not null);
    }

    public bool CanWrite => _text is not null;

    /// <summary>A black text with its middle in this point of the baseline</summary>
    public CdrObject Text(string value, CdrFont font, double centerX, double baseline)
    {
        var result = _numbers.Copy(_text ?? throw new ArgumentException("У файлі Corel немає жодного тексту, з якого можна зробити новий. Додайте в шаблон текст «Прізвище ім'я»"));
        var own = Dress(Samples.Value.Own);
        result.Properties.StyleJson = own;
        result.Chunk.ChildList("lgob")!.Child("loda")!.Data = result.Properties.ToBytes();

        var text = result.Text!;
        Overwrite(text.Style, Dress(Samples.Value.Paragraph));
        text.FirstLetter.Clear();
        text.FirstLetter["character"] = new JsonObject();
        result.Chunk.Child("txsm")!.Data = text.Write(value);
        // Corel counts from the left end, so the middle is found here
        var width = FontWidths.Of(value, font.Name, font.Bold) * font.Size;
        result.Matrix = new(1, 0, (centerX - width / 2) * 10_000, 0, 1, baseline * 10_000);
        result.Box = new(centerX - width / 2, baseline + font.Size * 0.76, centerX + width / 2, baseline - font.Size * 0.22);
        return result;

        JsonObject Dress(JsonObject sample)
        {
            var style = (JsonObject)sample.DeepClone();
            var size = Math.Round(font.Size * 10_000).ToString();
            foreach (var kind in new[] { "latin", "RTL", "farEast" })
                if (style["character"]?[kind] is JsonObject f) f["size"] = size;
            if (style["character"]?["latin"] is JsonObject latin)
            {
                latin["font"] = font.Name;
                latin["weight"] = font.Bold ? "4096" : "64";
                latin["italic"] = font.Italic ? "1" : "0";
            }
            return style;
        }
    }

    /// <summary>A black shape without a line around it. The points are in millimetres, y goes up</summary>
    /// <param name="white">How dark white shapes are, in per cent: on a sheet without a ribbon they would not be seen</param>
    public CdrObject Curve(VectorPath path, int white = 0)
    {
        var result = _numbers.Copy(CdrObject.From(Samples.Value.Curve)!);
        var points = path.Points;
        var shape = new MemoryStream();
        void Put(int v) => shape.Write(BitConverter.GetBytes(v));
        Put(points.Count);
        foreach (var (x, y, _) in points)
        {
            Put(CdrObject.Round(x));
            Put(CdrObject.Round(y));
        }
        foreach (var (_, _, type) in points) shape.WriteByte(type);
        result.Properties[CdrProperties.Shape] = shape.ToArray();

        var style = result.Properties.StyleJson!;
        var fill = (JsonObject)style["fill"]!;
        fill["primaryColor"] = $"CMYK,USER,0,0,0,{(path.White ? white : 100)},100,00000000-0000-0000-0000-000000000000";
        fill["winding"] = path.EvenOdd ? "0" : "1";
        result.Properties.StyleJson = style;
        result.Chunk.ChildList("lgob")!.Child("loda")!.Data = result.Properties.ToBytes();
        result.Matrix = new(1, 0, 0, 0, 1, 0);
        result.Box = new(points.Min(p => p.X), points.Max(p => p.Y), points.Max(p => p.X), points.Min(p => p.Y));
        return result;
    }

    private static void Overwrite(JsonObject target, JsonObject source)
    {
        target.Clear();
        foreach (var (key, value) in source) target[key] = value?.DeepClone();
    }
}
