using System.Text.RegularExpressions;

namespace VypusknykPlus.Application.Services;

/// <summary>
/// Where a visitor of the shop came from. The shop works it out from the referrer (src/utils/channel.ts, the same list)
/// and sends only this word. Not to be confused with OrderSource: that one says who filled the order in.
/// </summary>
public static partial class VisitChannel
{
    public static readonly string[] All =
        ["direct", "google", "google_ads", "bing", "chatgpt", "claude", "perplexity", "gemini", "copilot", "facebook", "instagram", "telegram", "viber", "tiktok", "other"];

    /// <summary>Null for anything unknown: statistics is no reason to refuse a request.</summary>
    public static string? Known(string? channel) => All.Contains(channel) ? channel : null;

    /// <summary>The click on a Google ad, "gclid=...". By it Google can be told which ad has brought a paid order. Null for anything else.</summary>
    public static string? AdClick(string? click) => click is not null && ClickRegex().IsMatch(click) ? click : null;

    // gbraid and wbraid come instead of gclid from some iPhones
    [GeneratedRegex(@"\A(gclid|gbraid|wbraid)=[A-Za-z0-9_-]{10,250}\z")]
    private static partial Regex ClickRegex();
}
