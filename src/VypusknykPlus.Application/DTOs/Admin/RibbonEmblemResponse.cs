namespace VypusknykPlus.Application.DTOs.Admin;

public class RibbonEmblemResponse
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? SvgUrlLeft { get; set; }
    public string? SvgUrlRight { get; set; }
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
    public int Position { get; set; }
}

public class SaveRibbonEmblemRequest
{
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    /// <summary>Without it the place stays as it is, and a new emblem goes to the end</summary>
    public int? Position { get; set; }
}
