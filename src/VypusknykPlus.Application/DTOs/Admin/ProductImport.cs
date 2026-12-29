using System.Text.Json;
using System.Text.Json.Serialization;

namespace VypusknykPlus.Application.DTOs.Admin;

/// <summary>A sheet of the table as it is in the file: rows of cells, empty ones too</summary>
public record ProductImportSheet(string Name, List<List<JsonElement>> Rows);

public class ProductImportRequest
{
    public List<ProductImportSheet> Sheets { get; set; } = [];
    /// <summary>Columns with an unknown name become characteristics. Otherwise they are skipped</summary>
    public bool AddUnknown { get; set; }
    /// <summary>New products are saved hidden. For the AI assistant: a person opens them to buyers</summary>
    [JsonIgnore]
    public bool HideNew { get; set; }
}

public record ProductImportChange(string Field, string Old, string New);

public class ProductImportRow
{
    public const string New = "new", Changed = "changed", Same = "same", Error = "error";

    public string Sheet { get; set; } = "";
    /// <summary>Number of the row as Excel shows it</summary>
    public int Row { get; set; }
    public string Name { get; set; } = "";
    public string Status { get; set; } = Same;
    public long? ProductId { get; set; }
    /// <summary>Buyers will not see the product after saving</summary>
    public bool Hidden { get; set; }
    public List<ProductImportChange> Changes { get; set; } = [];
    /// <summary>New photos: links to download from and names of files to send</summary>
    public List<string> Photos { get; set; } = [];
    public List<string> Errors { get; set; } = [];
}

/// <param name="UnknownColumns">Columns that are neither a field nor a known characteristic</param>
public record ProductImportResponse(List<ProductImportRow> Rows, List<string> UnknownColumns);

public record ProductImageLinkRequest(string? Url);
