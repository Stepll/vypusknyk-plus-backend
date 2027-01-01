namespace VypusknykPlus.Application.Entities;

/// <summary>A single row. Not in AppSettings, because those are open to every visitor of the shop.</summary>
public class AdsSettings
{
    public const long Only = 1;

    public long Id { get; set; } = Only;
    /// <summary>What all running campaigns together may spend in a month, hryvnias without VAT.</summary>
    public decimal MonthlyLimit { get; set; }
}
