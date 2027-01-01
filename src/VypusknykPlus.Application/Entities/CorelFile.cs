namespace VypusknykPlus.Application.Entities;

/// <summary>A CorelDRAW file with templates of ribbons, as the shop draws them: many ribbons on one page</summary>
public class CorelFile : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public long Size { get; set; }
    /// <summary>In the private storage: the file is here with ".cdr", the picture of its page with ".svg.gz"</summary>
    public string StorageKey { get; set; } = string.Empty;
}

/// <summary>One ribbon of a CorelDRAW file: which objects it is made of and which of them are the texts to replace</summary>
public class CorelTemplate : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public long FileId { get; set; }
    public CorelFile File { get; set; } = null!;
    /// <summary>The numbers that Corel itself gives to objects, they stay the same when the file is saved again</summary>
    public long[] ObjectIds { get; set; } = [];
    public long? NameObjectId { get; set; }
    public long? ClassObjectId { get; set; }
    public long? SchoolObjectId { get; set; }
    /// <summary>The picture in the private storage, with ".svg.gz"</summary>
    public string StorageKey { get; set; } = string.Empty;
}
