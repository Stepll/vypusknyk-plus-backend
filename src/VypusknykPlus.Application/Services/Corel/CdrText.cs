using System.Text;
using System.Text.Json.Nodes;

namespace VypusknykPlus.Application.Services.Corel;

/// <summary>The letters of a text object ("txsm") with one paragraph: its number, place, font and the text itself</summary>
public sealed class CdrText
{
    private const int IdAt = 0x2d, MatrixAt = 0x31, ParagraphsAt = 0x6d, ParagraphAt = 0x71;

    private readonly byte[] _head;
    private readonly byte[] _paragraph;
    /// <summary>How the first letter differs from the font of the paragraph. Parts with another look are not kept when the text changes</summary>
    private readonly byte[] _run;

    public string Value { get; private set; }
    public JsonObject Style { get; }
    /// <summary>The look of the first letter when it is not the one of the paragraph</summary>
    public JsonObject FirstLetter { get; }

    private CdrText(byte[] head, byte[] paragraph, JsonObject style, byte[] run, JsonObject firstLetter, string value) =>
        (_head, _paragraph, Style, _run, FirstLetter, Value) = (head, paragraph, style, run, firstLetter, value);

    public uint ObjectId
    {
        get => CdrFile.U32(_head, IdAt);
        set => BitConverter.GetBytes(value).CopyTo(_head, IdAt);
    }

    public CdrMatrix Matrix
    {
        get => CdrMatrix.Read(_head, MatrixAt);
        set => value.Write(_head, MatrixAt);
    }

    /// <summary>Null for an empty text and for one that is built in a way we don't know</summary>
    public static CdrText? Read(byte[] b)
    {
        try
        {
            if (CdrFile.U32(b, ParagraphsAt) != 1) return null;
            var p = ParagraphAt + 6;
            var paragraph = b[ParagraphAt..p];
            var style = Json(ref p);
            var runs = new List<(byte[] Head, JsonObject Style)>();
            for (var left = U32(ref p); left > 0; left--)
            {
                var start = p + 4;
                p = start + 2;
                var letters = U32(ref p);
                if (b[start] != 4 || b[start + 1] != 0 || letters > 20) return null;
                p += 2 * letters;
                runs.Add((b[start..p], Json(ref p)));
            }

            var count = U32(ref p);
            var flags = p;
            p += 8 * count;
            var end = U32(ref p) + p;
            if (count == 0 || end > b.Length) return null;
            var text = new StringBuilder();
            for (var i = 0; i < count; i++)
            {
                var wide = (b[flags + 8 * i] & 1) == 1;
                text.Append(wide ? BitConverter.ToChar(b, p) : Narrow(b[p]));
                p += wide ? 2 : 1;
            }
            if (p != end) return null;
            var first = runs.Count == 0 ? ([], []) : runs[Math.Min(b[flags + 2] >> 1, runs.Count - 1)];
            return new(b[..ParagraphsAt], paragraph, style, first.Head, first.Style, text.ToString());
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or System.Text.Json.JsonException or OverflowException)
        {
            return null;
        }

        int U32(ref int p) => checked((int)CdrFile.U32(b, (p += 4) - 4));
        JsonObject Json(ref int p)
        {
            var length = U32(ref p);
            return CdrJson.Parse(b.AsSpan((p += length) - length, length));
        }
    }

    /// <summary>Old fonts keep Ukrainian letters in the places of one byte</summary>
    private static char Narrow(byte b) => b < 0x80 ? (char)b : Cp1251.Value[b - 0x80];
    private static readonly Lazy<string> Cp1251 = new(() =>
        "ЂЃ‚ѓ„…†‡€‰Љ‹ЊЌЋЏђ‘’“”•–—\u0098™љ›њќћџ\u00a0ЎўЈ¤Ґ¦§Ё©Є«¬\u00ad®Ї°±Ііґµ¶·ё№є»јЅѕї" + string.Concat(Enumerable.Range(0x410, 64).Select(c => (char)c)));

    public byte[] Write(string value)
    {
        Value = value;
        var result = new MemoryStream();
        void Put(int v) => result.Write(BitConverter.GetBytes(v));
        void Json(JsonObject json)
        {
            var bytes = CdrJson.Bytes(json);
            Put(bytes.Length);
            result.Write(bytes);
        }

        result.Write(_head);
        Put(1);
        result.Write(_paragraph);
        Json(Style);
        Put(_run.Length > 0 ? 1 : 0);
        if (_run.Length > 0)
        {
            Put(value.Length + 1); // the end of the paragraph is counted too
            result.Write(_run);
            Json(FirstLetter);
        }
        Put(value.Length);
        foreach (var c in value) result.Write([(byte)(c < 0x80 ? 0 : 1), 0, 0, 0, 0, 0, 0, 0]);
        Put(value.Sum(c => c < 0x80 ? 1 : 2));
        foreach (var c in value) result.Write(c < 0x80 ? [(byte)c] : BitConverter.GetBytes(c));
        result.WriteByte(0);
        return result.ToArray();
    }
}
