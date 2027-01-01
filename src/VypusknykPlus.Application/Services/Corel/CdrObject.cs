using System.Buffers.Binary;
using System.Text.Json.Nodes;

namespace VypusknykPlus.Application.Services.Corel;

/// <summary>An object on a page, or a group of them. An effect with the shapes that it has drawn is a group too</summary>
public sealed class CdrObject
{
    public const int Group = 0, Rectangle = 1, Ellipse = 2, Curve = 3, ArtisticText = 4, Picture = 5, ParagraphText = 6, Guideline = 22;
    private const double Unit = 10_000; // in one millimetre

    public CdrChunk Chunk { get; }
    public CdrProperties Properties { get; }
    public bool IsGroup => Chunk.List is "grp " or "lnkg";

    private CdrObject(CdrChunk chunk) =>
        (Chunk, Properties) = (chunk, new(chunk.ChildList("lgob")?.Child("loda")?.Data ?? throw new InvalidDataException()));

    /// <summary>Null for what is not an object or has no place on the page</summary>
    public static CdrObject? From(CdrChunk chunk) =>
        chunk.List is "obj " or "grp " or "lnkg" && chunk.Child("usdn") is not null && chunk.Child("bbox") is { Data.Length: 16 } && chunk.ChildList("lgob")?.Child("loda") is not null
            ? new(chunk) : null;

    public long Id => CdrFile.U32(Chunk.Child("usdn")!.Data, 0);

    public CdrBox Box
    {
        get
        {
            var b = Chunk.Child("bbox")!.Data;
            double V(int i) => BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(4 * i)) / Unit;
            return new(Math.Min(V(0), V(2)), Math.Max(V(1), V(3)), Math.Max(V(0), V(2)), Math.Min(V(1), V(3)));
        }
        set
        {
            int[] sides = [Round(value.Left), Round(value.Top), Round(value.Right), Round(value.Bottom)];
            Write("bbox", sides);
            Write("obbx", [.. sides, .. sides]);

            void Write(string id, int[] values)
            {
                if (Chunk.Child(id) is { } chunk) chunk.Data = [.. values.SelectMany(BitConverter.GetBytes)];
            }
        }
    }

    public IEnumerable<CdrObject> Children => Chunk.Children.Select(From).OfType<CdrObject>();
    /// <summary>The objects inside the groups, or the object itself</summary>
    public IEnumerable<CdrObject> Leaves => IsGroup ? Children.SelectMany(c => c.Leaves) : [this];

    private CdrChunk? Transform => Chunk.ChildList("lgob")!.ChildList("trfl")?.Child("trfd");
    private static int MatrixAt(byte[] transform) => (int)CdrFile.U32(transform, 16) + 16;

    public CdrMatrix Matrix
    {
        get => Transform is { } t ? CdrMatrix.Read(t.Data, MatrixAt(t.Data)) : new(1, 0, 0, 0, 1, 0);
        set
        {
            if (Transform is { } t) value.Write(t.Data, MatrixAt(t.Data));
            if (Text is not { } text) return;
            text.Matrix = value;
            Chunk.Child("txsm")!.Data = text.Write(text.Value);
        }
    }

    /// <summary>Null when it is not a text or the text is empty</summary>
    public CdrText? Text => Chunk.Child("txsm") is { } t ? CdrText.Read(t.Data) : null;

    public void Move(double dx, double dy)
    {
        foreach (var o in Chunk.All().Select(From).OfType<CdrObject>())
        {
            foreach (var id in new[] { "bbox", "obbx" })
            {
                var b = o.Chunk.Child(id)?.Data ?? [];
                for (var i = 0; i + 4 <= b.Length; i += 4)
                    BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(i), BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(i)) + Round(i % 8 == 0 ? dx : dy));
            }
            if (o.Transform is { } t) MoveMatrix(t.Data, MatrixAt(t.Data));
            if (o.Chunk.Child("txsm") is { } text) MoveMatrix(text.Data, 0x31);
        }

        void MoveMatrix(byte[] b, int at)
        {
            var m = CdrMatrix.Read(b, at);
            (m with { X = m.X + dx * Unit, Y = m.Y + dy * Unit }).Write(b, at);
        }
    }

    /// <summary>
    /// Writes another text on the same line, from this place to the right. Only for a text that is almost straight, it becomes straight.
    /// The width is the one that the text will have, see <see cref="FontWidths"/>
    /// </summary>
    public void SetText(string value, double left, double width, double scale = 1)
    {
        var (text, box, m) = (Text!, Box, Matrix);
        Restyle(text.Style);
        Restyle(text.FirstLetter);
        if (scale != 1 && Properties.StyleJson is { } own)
        {
            Restyle(own);
            Properties.StyleJson = own;
            Chunk.ChildList("lgob")!.Child("loda")!.Data = Properties.ToBytes();
        }
        m = m.Straighten(box.CenterX * Unit);
        m = m with { X = m.X + (left - box.Left) * Unit };
        text.Matrix = m;
        Chunk.Child("txsm")!.Data = text.Write(value);
        if (Transform is { } t) m.Write(t.Data, MatrixAt(t.Data));

        var baseline = m.Y / Unit;
        Box = new(left, baseline + (box.Top - baseline) * scale, left + width, baseline + (box.Bottom - baseline) * scale);

        void Restyle(JsonObject style)
        {
            if (scale == 1 || style["character"] is not JsonObject letters) return;
            foreach (var kind in new[] { "latin", "RTL", "farEast" })
                if (letters[kind] is JsonObject font && font["size"] is not null) font["size"] = Math.Round(style.Number("character", kind, "size") * scale).ToString();
        }
    }

    internal static int Round(double mm) => (int)Math.Round(mm * Unit);
}

/// <summary>Gives copied objects numbers of their own: two objects with one number share a text</summary>
public sealed class CdrNumbers(CdrFile file)
{
    private uint _object = Largest(file, "usdn");
    // A pair can be left from objects that are not in the file any more, and a new object must not get into it
    private uint _text = file.Links.Pairs.Select(p => Math.Max(p.First, p.Second)).Append(Largest(file, "spnd")).Max();

    /// <summary>Copies of objects that belong together, and the old numbers of their parts with the copies</summary>
    public List<CdrObject> Copy(IEnumerable<CdrObject> sources, Dictionary<long, CdrObject> copies)
    {
        var numbers = new Dictionary<uint, uint>();
        var result = sources.Select(s => Copy(s, copies, numbers)).ToList();
        file.Links.Copy(numbers);
        return result;
    }

    public CdrObject Copy(CdrObject source) => Copy(source, null, null);

    private CdrObject Copy(CdrObject source, Dictionary<long, CdrObject>? copies, Dictionary<uint, uint>? numbers)
    {
        var chunk = source.Chunk.Copy();
        foreach (var part in chunk.All().Select(CdrObject.From).OfType<CdrObject>().ToList())
        {
            copies?.Add(part.Id, part);
            BitConverter.GetBytes(++_object).CopyTo(part.Chunk.Child("usdn")!.Data, 0);
            if (part.Chunk.Child("spnd") is not { } number) continue;
            numbers?.Add(CdrFile.U32(number.Data, 0), _text + 1);
            BitConverter.GetBytes(++_text).CopyTo(number.Data, 0);
            if (part.Chunk.Child("txsm") is { } text) BitConverter.GetBytes(_text).CopyTo(text.Data, 0x2d);
        }
        return CdrObject.From(chunk)!;
    }

    private static uint Largest(CdrFile file, string id) =>
        file.Tree.All().Where(c => c.Id == id).Select(c => CdrFile.U32(c.Data, 0)).DefaultIfEmpty().Max();
}

/// <summary>The first page with drawings: the layers and what lies on them</summary>
public sealed class CdrPage
{
    public CdrChunk Chunk { get; }
    private readonly List<CdrChunk> _layers, _otherLayers;

    public CdrPage(CdrFile file)
    {
        // The first page is the master one, with the guides and the grid
        Chunk = file.Tree.Children.Where(c => c.List == "page").Skip(1).FirstOrDefault(p => p.All().Any(c => c.List is "obj " or "grp "))
            ?? throw new ArgumentException("У файлі Corel немає жодного об'єкта");
        _layers = Layers(Chunk);
        _otherLayers = [.. file.Tree.Children.Where(c => c.List == "page" && c != Chunk).SelectMany(Layers)];

        static List<CdrChunk> Layers(CdrChunk page) => [.. (page.ChildList("gobj")?.Children ?? []).Where(c => c.List == "layr")];
    }

    /// <summary>The first one lies on top of the others</summary>
    public List<CdrObject> Objects => [.. On(_layers)];

    private static IEnumerable<CdrObject> On(IEnumerable<CdrChunk> layers) =>
        layers.SelectMany(l => l.Children).Select(CdrObject.From).OfType<CdrObject>().Where(o => o.Properties.Kind != CdrObject.Guideline);

    /// <summary>Puts these objects on the page instead of all that were there, the other pages become empty</summary>
    public void Replace(IEnumerable<CdrObject> objects)
    {
        var all = objects.ToList();
        var target = _layers.Last(l => l.Children.Any(c => c.List is "obj " or "grp "));
        foreach (var layer in _layers) layer.Children.RemoveAll(c => c.List is not null and not "lgob");
        target.Children.AddRange(all.Select(o => o.Chunk));
        // What lies on the master page is seen on every page
        var others = On(_otherLayers).Select(o => o.Chunk).ToHashSet();
        foreach (var layer in _otherLayers) layer.Children.RemoveAll(others.Contains);
        if (all.Count == 0) return;

        var box = CdrBox.Around(all.Select(o => o.Box));
        int[] sides = [CdrObject.Round(box.Left), CdrObject.Round(box.Top), CdrObject.Round(box.Right), CdrObject.Round(box.Bottom)];
        if (Chunk.Child("bbox") is { } b) b.Data = [.. sides.SelectMany(BitConverter.GetBytes)];
        if (Chunk.Child("obbx") is { } o) o.Data = [.. sides.Concat(sides).SelectMany(BitConverter.GetBytes)];
    }
}
