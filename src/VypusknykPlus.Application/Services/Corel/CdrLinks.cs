namespace VypusknykPlus.Application.Services.Corel;

/// <summary>
/// Pairs of objects that belong together ("lnkt"): a frame and the text inside it, an effect and the curve it is made from.
/// An object is known here by its "spnd". CorelDRAW says that a file is missing a linked object when one of a pair is not in it
/// </summary>
public sealed class CdrLinks
{
    private const int FirstAt = 4, SecondAt = 8;
    private readonly List<byte[]> _pairs = [];

    public IEnumerable<(uint First, uint Second)> Pairs => _pairs.Select(p => (CdrFile.U32(p, FirstAt), CdrFile.U32(p, SecondAt)));

    internal CdrLinks(CdrChunk tree)
    {
        if (Table(tree) is not { } table) return;
        var b = table.Data;
        int count = (int)CdrFile.U32(b, 4), offsets = (int)CdrFile.U32(b, 8);
        // The last offset is the end of the last pair
        for (var i = 0; i < count; i++) _pairs.Add(b[(int)CdrFile.U32(b, offsets + 4 * i)..(int)CdrFile.U32(b, offsets + 4 * i + 4)]);
    }

    /// <summary>Copies of both objects of a pair are a pair too. The numbers are the old ones with the new ones</summary>
    public void Copy(IReadOnlyDictionary<uint, uint> numbers)
    {
        foreach (var pair in _pairs.ToList())
        {
            if (!numbers.TryGetValue(CdrFile.U32(pair, FirstAt), out var first) || !numbers.TryGetValue(CdrFile.U32(pair, SecondAt), out var second)) continue;
            byte[] copy = [.. pair];
            BitConverter.GetBytes(first).CopyTo(copy, FirstAt);
            BitConverter.GetBytes(second).CopyTo(copy, SecondAt);
            _pairs.Add(copy);
        }
    }

    /// <summary>Leaves only the pairs that are in the file. A file without pairs has no table</summary>
    internal void Write(CdrChunk tree)
    {
        if (Table(tree) is not { } table) return;
        var present = tree.All().Where(c => c.Id == "spnd").Select(c => CdrFile.U32(c.Data, 0)).ToHashSet();
        _pairs.RemoveAll(p => !present.Contains(CdrFile.U32(p, FirstAt)) || !present.Contains(CdrFile.U32(p, SecondAt)));
        if (_pairs.Count == 0)
        {
            Document(tree)!.Children.Remove(table);
            return;
        }
        var result = new MemoryStream();
        void Put(int v) => result.Write(BitConverter.GetBytes(v));
        var start = 12 + 4 * (_pairs.Count + 1);
        Put(start + _pairs.Sum(p => p.Length));
        Put(_pairs.Count);
        Put(12);
        foreach (var pair in _pairs)
        {
            Put(start);
            start += pair.Length;
        }
        Put(start);
        foreach (var pair in _pairs) result.Write(pair);
        table.Data = result.ToArray();
    }

    private static CdrChunk? Document(CdrChunk tree) => tree.ChildList("doc ");
    private static CdrChunk? Table(CdrChunk tree) => Document(tree)?.Child("lnkt");
}
