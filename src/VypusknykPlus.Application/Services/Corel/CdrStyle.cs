using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VypusknykPlus.Application.Services.Corel;

/// <summary>What an object is: its kind and numbered properties ("loda")</summary>
public sealed class CdrProperties
{
    public const int Outline = 10, Fill = 20, Shape = 30, Style = 201;

    public uint Kind { get; }
    private readonly List<(uint Id, byte[] Value)> _items = [];

    public CdrProperties(byte[] b)
    {
        int count = (int)CdrFile.U32(b, 4), offsets = (int)CdrFile.U32(b, 8), ids = (int)CdrFile.U32(b, 12);
        Kind = CdrFile.U32(b, 16);
        // The ids go backwards, and the last offset is the end of the last value
        for (var i = 0; i < count; i++)
            _items.Add((CdrFile.U32(b, ids + 4 * (count - 1 - i)), b[(int)CdrFile.U32(b, offsets + 4 * i)..(int)CdrFile.U32(b, offsets + 4 * i + 4)]));
    }

    public byte[]? this[int id]
    {
        get => _items.Find(i => i.Id == id).Value;
        set => _items[_items.FindIndex(i => i.Id == id)] = ((uint)id, value!);
    }

    /// <summary>Colours, lines and fonts, as JSON</summary>
    public JsonObject? StyleJson
    {
        get => this[Style] is { Length: > 8 } v ? CdrJson.Parse(v.AsSpan(8, (int)CdrFile.U32(v, 4))) : null;
        set
        {
            var json = CdrJson.Bytes(value!);
            this[Style] = [.. this[Style]!.AsSpan(0, 4), .. BitConverter.GetBytes(json.Length), .. json];
        }
    }

    public byte[] ToBytes()
    {
        var start = 20 + 4 * (_items.Count + 1) + 4 * _items.Count;
        var result = new MemoryStream();
        void Put(int v) => result.Write(BitConverter.GetBytes(v));
        Put(start + _items.Sum(i => i.Value.Length));
        Put(_items.Count);
        Put(20);
        Put(20 + 4 * (_items.Count + 1));
        Put((int)Kind);
        foreach (var (_, value) in _items)
        {
            Put(start);
            start += value.Length;
        }
        Put(start);
        foreach (var (id, _) in Enumerable.Reverse(_items)) Put((int)id);
        foreach (var (_, value) in _items) result.Write(value);
        return result.ToArray();
    }
}

internal static class CdrJson
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static JsonObject Parse(ReadOnlySpan<byte> json) => (JsonObject)JsonNode.Parse(json)!;
    public static byte[] Bytes(JsonObject json) => Encoding.UTF8.GetBytes(json.ToJsonString(Options).ReplaceLineEndings("\n"));

    public static string? Text(this JsonObject? json, params string[] path)
    {
        JsonNode? node = json;
        foreach (var key in path) node = (node as JsonObject)?[key];
        return node is JsonValue v ? v.ToString() : null;
    }

    public static double Number(this JsonObject? json, params string[] path) =>
        double.TryParse(json.Text(path), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : 0;
}

/// <summary>x' = A·x + B·y + X, y' = C·x + D·y + Y. Lengths are in 1/10000 mm, y goes up</summary>
public readonly record struct CdrMatrix(double A, double B, double X, double C, double D, double Y)
{
    public static CdrMatrix Read(byte[] b, int at)
    {
        double D(int i) => BinaryPrimitives.ReadDoubleLittleEndian(b.AsSpan(at + 8 * i, 8));
        return new(D(0), D(1), D(2), D(3), D(4), D(5));
    }

    public void Write(byte[] b, int at)
    {
        double[] values = [A, B, X, C, D, Y];
        for (var i = 0; i < 6; i++) BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(at + 8 * i, 8), values[i]);
    }

    /// <summary>A text put by hand may lean by a degree or two, and it is still one that stands straight</summary>
    public bool AlmostStraight => A > 0 && D > 0 && Math.Abs(C) <= 0.05 * A;

    /// <summary>The same without the turn: the size and the slant of the letters stay, and so does the height at this x</summary>
    public CdrMatrix Straighten(double x)
    {
        if (Math.Abs(C) < 1e-3) return this;
        var a = Math.Sqrt(A * A + C * C);
        return new(a, (A * B + C * D) / a, X, 0, (A * D - B * C) / a, Y + C / A * (x - X));
    }

    public (double X, double Y) Apply(double x, double y) => (A * x + B * y + X, C * x + D * y + Y);
}

/// <summary>Left, top, right, bottom in millimetres, y goes up as in Corel</summary>
public readonly record struct CdrBox(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Top - Bottom;
    public double CenterX => (Left + Right) / 2;
    public double CenterY => (Top + Bottom) / 2;

    public CdrBox Join(CdrBox o) => new(Math.Min(Left, o.Left), Math.Max(Top, o.Top), Math.Max(Right, o.Right), Math.Min(Bottom, o.Bottom));
    public CdrBox Move(double dx, double dy) => new(Left + dx, Top + dy, Right + dx, Bottom + dy);
    public static CdrBox Around(IEnumerable<CdrBox> boxes) => boxes.Aggregate((a, b) => a.Join(b));
}
