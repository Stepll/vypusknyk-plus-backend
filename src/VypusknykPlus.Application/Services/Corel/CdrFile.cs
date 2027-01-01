using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace VypusknykPlus.Application.Services.Corel;

/// <summary>A piece of a CorelDRAW file: a list of other pieces, or a value</summary>
public sealed class CdrChunk
{
    public required string Id { get; init; }
    /// <summary>"obj " for an object, "grp " for a group, "layr" for a layer. Null when it is a value</summary>
    public string? List { get; init; }
    public List<CdrChunk> Children { get; init; } = [];
    /// <summary>The data file the value lies in, -1 when it lies in the tree itself</summary>
    public int File { get; init; } = -1;
    /// <summary>How many bytes of a value in the tree are used, such a value always takes 8</summary>
    public uint InlineLength { get; init; }
    public byte[] Data { get; set; } = [];

    public CdrChunk? Child(string id) => Children.Find(c => c.Id == id);
    public CdrChunk? ChildList(string list) => Children.Find(c => c.List == list);
    public IEnumerable<CdrChunk> All() => Children.SelectMany(c => c.All()).Prepend(this);

    /// <summary>The place and the numbers of a copy get changed byte by byte. Everything else, the shapes above all, is never changed in place,
    /// so copies share it: a drawing may have thousands of shapes, and an order hundreds of names</summary>
    public CdrChunk Copy() => new()
    {
        Id = Id, List = List, File = File, InlineLength = InlineLength,
        Data = Id is "bbox" or "obbx" or "trfd" or "txsm" or "usdn" or "spnd" ? [.. Data] : Data,
        Children = Children.ConvertAll(c => c.Copy()),
    };
}

/// <summary>
/// A CorelDRAW file, X7 and newer: a zip where content/root.dat holds the tree of the document and content/data/*.dat the values.
/// Every value of the tree is 16 bytes: the data file, the length, the offset. So a file is read into a tree and written back
/// whole, and the values of removed objects are gone by themselves. There is no official description of the format:
/// what is known here was found in files made by CorelDRAW 2017 and checked by opening the results in it.
/// </summary>
public sealed class CdrFile
{
    private const int MaxUnpacked = 400 * 1024 * 1024;
    private const string Root = "content/root.dat", List = "content/dataFileList.dat", Data = "content/data/";

    private readonly List<(string Name, bool Packed)> _order = [];
    private readonly Dictionary<string, byte[]> _parts = [];
    private readonly string[] _files;

    public CdrChunk Tree { get; }
    public CdrLinks Links { get; }

    private CdrFile(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Sum(e => e.Length) > MaxUnpacked) throw new ArgumentException("Файл Corel завеликий");
        foreach (var entry in zip.Entries)
        {
            if (!_parts.TryAdd(entry.FullName, Read(entry))) throw new InvalidDataException();
            _order.Add((entry.FullName, entry.FullName != "mimetype"));
        }
        _files = Encoding.UTF8.GetString(_parts[List]).Split('\n');
        Tree = ReadChunk(_parts[Root], 0, 0, out _);
        if (Tree.Id != "RIFF" || !Tree.List!.StartsWith("CDR")) throw new InvalidDataException();
        Links = new(Tree);
    }

    public static CdrFile Open(Stream stream)
    {
        try
        {
            return new(stream);
        }
        catch (Exception e) when (e is InvalidDataException or KeyNotFoundException or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            throw new ArgumentException("Це не файл CorelDRAW або він збережений у версії, старішій за X7. Відкрийте його в Corel і збережіть знову");
        }
    }

    /// <summary>An empty A4 page with two sample objects: a text and a curve</summary>
    public static CdrFile Blank()
    {
        using var stream = typeof(CdrFile).Assembly.GetManifestResourceStream("blank.cdr")!;
        return new(stream);
    }

    public void Save(Stream stream)
    {
        var data = _files.ToDictionary(f => f, _ => new MemoryStream());
        var root = new MemoryStream();
        Links.Write(Tree);
        Write(Tree, root, data);

        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var (name, packed) in _order)
        {
            using var entry = zip.CreateEntry(name, packed ? CompressionLevel.Optimal : CompressionLevel.NoCompression).Open();
            // Only what the tree needs is kept
            if (name == Root) root.WriteTo(entry);
            else if (name.StartsWith(Data) && data.TryGetValue(name[Data.Length..], out var content)) content.WriteTo(entry);
            else entry.Write(_parts[name]);
        }
    }

    private CdrChunk ReadChunk(byte[] b, int at, int depth, out int next)
    {
        if (depth > 200) throw new InvalidDataException();
        var id = Encoding.Latin1.GetString(b, at, 4);
        var size = checked((int)U32(b, at + 4));
        next = at + 8 + size + (size & 1);
        if (at + 8 + size > b.Length) throw new InvalidDataException();

        if (id is "RIFF" or "LIST")
        {
            var children = new List<CdrChunk>();
            for (var p = at + 12; p + 8 <= at + 8 + size;) children.Add(ReadChunk(b, p, depth + 1, out p));
            return new() { Id = id, List = Encoding.Latin1.GetString(b, at + 8, 4), Children = children };
        }
        if (size != 16) throw new InvalidDataException();
        var (file, length, offset) = (U32(b, at + 8), U32(b, at + 12), U32(b, at + 16));
        if (file == uint.MaxValue) return new() { Id = id, InlineLength = length, Data = b[(at + 16)..(at + 24)] };
        return new() { Id = id, File = (int)file, Data = _parts[Data + _files[file]].AsSpan(checked((int)offset), checked((int)length)).ToArray() };
    }

    private void Write(CdrChunk chunk, MemoryStream root, Dictionary<string, MemoryStream> data)
    {
        root.Write(Encoding.Latin1.GetBytes(chunk.Id));
        var sizeAt = root.Position;
        Put(root, 0);
        if (chunk.List is not null)
        {
            root.Write(Encoding.Latin1.GetBytes(chunk.List));
            foreach (var child in chunk.Children) Write(child, root, data);
        }
        else if (chunk.File < 0)
        {
            Put(root, uint.MaxValue);
            Put(root, chunk.InlineLength);
            root.Write(chunk.Data);
        }
        else
        {
            var content = data[_files[chunk.File]];
            Put(root, (uint)chunk.File);
            Put(root, (uint)chunk.Data.Length);
            Put(root, (uint)content.Position);
            Put(root, 0);
            content.Write(chunk.Data);
        }
        var end = root.Position;
        root.Position = sizeAt;
        Put(root, (uint)(end - sizeAt - 4));
        root.Position = end;
    }

    private static byte[] Read(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        var content = new byte[entry.Length];
        stream.ReadExactly(content);
        return content;
    }

    private static void Put(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        stream.Write(bytes);
    }

    internal static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at, 4));
}
