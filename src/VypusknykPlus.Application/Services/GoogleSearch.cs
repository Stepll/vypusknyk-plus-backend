using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;

namespace VypusknykPlus.Application.Services;

public interface IGoogleSearch
{
    /// <summary>How the shop is found in the ordinary Google search, without ads. Both days are included.</summary>
    Task<GoogleSearchResponse> GetAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
}

/// <summary>Google Search Console. Only reads, though the service account could do more there.</summary>
public partial class GoogleSearch(IGoogleServiceAccount google, AppDbContext db, IMemoryCache cache, ILogger<GoogleSearch> logger) : IGoogleSearch
{
    private const string Url = "https://searchconsole.googleapis.com/webmasters/v3/sites/sc-domain%3Avypusk.com.ua/searchAnalytics/query";
    private const string Scope = "https://www.googleapis.com/auth/webmasters.readonly";
    private const int Rows = 50;

    public async Task<GoogleSearchResponse> GetAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to < from) throw new ArgumentException("Кінець періоду раніше за початок");
        var key = $"google-search:{from:yyyyMMdd}:{to:yyyyMMdd}";
        if (cache.TryGetValue(key, out GoogleSearchResponse? saved) && saved is not null) return saved;

        var total = QueryAsync(null);
        var queries = QueryAsync("query");
        var pages = QueryAsync("page");
        await Task.WhenAll(total, queries, pages);

        var answer = new GoogleSearchResponse
        {
            Total = (await total).FirstOrDefault() ?? new(),
            Queries = await queries,
            Pages = await pages,
        };
        await NamePagesAsync(answer.Pages, ct);
        return cache.Set(key, answer, TimeSpan.FromHours(1)); // Google itself updates them a few times a day

        async Task<List<GoogleSearchRow>> QueryAsync(string? dimension)
        {
            var body = new JsonObject
            {
                ["startDate"] = $"{from:yyyy-MM-dd}", ["endDate"] = $"{to:yyyy-MM-dd}", ["rowLimit"] = Rows,
                ["dataState"] = "all", // with the last days, which may still change
                ["dimensions"] = dimension is null ? new JsonArray() : new JsonArray(dimension),
            };
            var (ok, found) = await google.PostAsync(Url, Scope, body, ct);
            if (!ok)
            {
                logger.LogWarning("Search Console refused: {Answer}", found.ToJsonString());
                throw new GoogleException("Google не віддав дані пошуку. Спробуйте пізніше");
            }
            return (found["rows"] as JsonArray ?? []).OfType<JsonNode>().Select(r => new GoogleSearchRow
            {
                Text = (r["keys"] as JsonArray)?.FirstOrDefault()?.ToString() ?? "",
                Clicks = (long)Number(r["clicks"]), Impressions = (long)Number(r["impressions"]), Position = Math.Round(Number(r["position"]), 1),
            }).ToList();
        }
    }

    /// <summary>A product page is shown by the name of the product.</summary>
    private async Task NamePagesAsync(List<GoogleSearchRow> pages, CancellationToken ct)
    {
        var ids = pages.ToDictionary(p => p, p => ProductRegex().Match(p.Text) is { Success: true } m ? long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0);
        var wanted = ids.Values.Where(i => i > 0).Distinct().ToList();
        var names = await db.Products.IgnoreQueryFilters().Where(p => wanted.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        foreach (var (page, id) in ids) page.Product = names.GetValueOrDefault(id);
    }

    private static double Number(JsonNode? value) => value is null ? 0 : double.Parse(value.ToString(), CultureInfo.InvariantCulture);

    [GeneratedRegex(@"/catalog/(\d{1,15})(?:[/?#]|$)")]
    private static partial Regex ProductRegex();
}
