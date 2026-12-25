namespace VypusknykPlus.Application.ValueObjects;

public class CertificateCustomization
{
    public long TemplateId { get; set; }
    public string TemplateName { get; set; } = string.Empty;
    public long PaperTypeId { get; set; }
    public string PaperTypeName { get; set; } = string.Empty;
    public string Orientation { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string BodyText { get; set; } = string.Empty;
    public string Organization { get; set; } = string.Empty;
    public string Year { get; set; } = string.Empty;
    public string SignerName { get; set; } = string.Empty;
    public string SignerTitle { get; set; } = string.Empty;
    public string Signer2Name { get; set; } = string.Empty;
    public string Signer2Title { get; set; } = string.Empty;
    public string AdditionalText { get; set; } = string.Empty;
    public long FontId { get; set; }
    public string FontFamily { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public string DesignName { get; set; } = string.Empty;
    public int NamesCount { get; set; }
    public List<string> Names { get; set; } = [];
}
