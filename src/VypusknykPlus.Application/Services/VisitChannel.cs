namespace VypusknykPlus.Application.Services;

/// <summary>
/// Where a visitor of the shop came from. The shop works it out from the referrer (src/utils/channel.ts, the same list)
/// and sends only this word. Not to be confused with OrderSource: that one says who filled the order in.
/// </summary>
public static class VisitChannel
{
    public static readonly string[] All =
        ["direct", "google", "bing", "chatgpt", "claude", "perplexity", "gemini", "copilot", "facebook", "instagram", "telegram", "viber", "tiktok", "other"];

    /// <summary>Null for anything unknown: statistics is no reason to refuse a request.</summary>
    public static string? Known(string? channel) => All.Contains(channel) ? channel : null;
}
