namespace VypusknykPlus.Application.Services;

/// <summary>The database keeps UTC; days in the shop are Kyiv days.</summary>
public static class KyivTime
{
    public static readonly TimeZoneInfo Zone =
        // Newer systems have only the new name, older ones only the old one
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Kyiv", out var zone) ? zone : TimeZoneInfo.FindSystemTimeZoneById("Europe/Kiev");

    public static DateTime From(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
    public static DateOnly Today => DateOnly.FromDateTime(From(DateTime.UtcNow));
    public static DateTime StartOf(DateOnly day) => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), Zone);
}
