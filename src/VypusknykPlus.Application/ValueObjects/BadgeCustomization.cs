namespace VypusknykPlus.Application.ValueObjects;

public class BadgePhotoTransform
{
    public double Scale { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Rotation { get; set; }
}

public class BadgeCustomization
{
    public long SizeId { get; set; }
    public string SizeLabel { get; set; } = string.Empty;
    public string TopText { get; set; } = string.Empty;
    public string BottomText { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public BadgePhotoTransform? PhotoTransform { get; set; }
    public long TextColorId { get; set; }
    public string TextColorHex { get; set; } = string.Empty;
    public double FontSize { get; set; }
    public string FontSlug { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public string DesignName { get; set; } = string.Empty;
    public int NamesCount { get; set; }
    public string NamesTextPosition { get; set; } = string.Empty;
    public List<string> Names { get; set; } = [];
}
