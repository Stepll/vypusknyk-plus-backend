namespace VypusknykPlus.Application.Entities;

/// <summary>How many times something happened on a Kyiv day. Only totals: nothing here tells who it was.</summary>
public class DailyCounter
{
    public DateOnly Day { get; set; }
    public string Name { get; set; } = string.Empty;
    public long Count { get; set; }
}
