namespace VypusknykPlus.Application.Entities;

public class RibbonEmblem : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? SvgKeyLeft { get; set; }
    public string? SvgKeyRight { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>The number kept in orders and saved designs (EmblemKey). Never changes, or old orders would get another emblem</summary>
    public int SortOrder { get; set; } = 0;
    /// <summary>The place in the list</summary>
    public int Position { get; set; }
}
