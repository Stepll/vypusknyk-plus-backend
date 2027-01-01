using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace VypusknykPlus.Application.Services.Ads;

public interface IGoogleAds
{
    string CustomerId { get; }
    /// <summary>Rows of a GAQL query. Google leaves out empty fields and sends whole numbers as strings.</summary>
    Task<List<JsonNode>> SearchAsync(string query, CancellationToken ct = default);
    /// <summary>All operations or none. Returns the resource names in the same order.</summary>
    Task<List<string>> MutateAsync(IEnumerable<JsonObject> operations);
}

/// <summary>REST API of Google Ads. GoogleAds:CustomerId is the number of the account without dashes.</summary>
public class GoogleAds(IGoogleServiceAccount google, IConfiguration config, ILogger<GoogleAds> logger) : IGoogleAds
{
    // Every version works for about a year: v26 until November 2027, https://developers.google.com/google-ads/api/docs/sunset-dates
    public const string ApiUrl = "https://googleads.googleapis.com/v26/";
    private const string Scope = "https://www.googleapis.com/auth/adwords";

    public string CustomerId => config["GoogleAds:CustomerId"] is { Length: > 0 } id ? id.Replace("-", "") : throw new GoogleException("Рекламу Google ще не під'єднано");

    public async Task<List<JsonNode>> SearchAsync(string query, CancellationToken ct = default)
    {
        var rows = new List<JsonNode>();
        string? page = null;
        do
        {
            var answer = await CallAsync("googleAds:search", new JsonObject { ["query"] = query, ["pageToken"] = page }, ct);
            rows.AddRange((answer["results"] as JsonArray ?? []).OfType<JsonNode>());
            page = (string?)answer["nextPageToken"];
        } while (!string.IsNullOrEmpty(page));
        return rows;
    }

    public async Task<List<string>> MutateAsync(IEnumerable<JsonObject> operations)
    {
        var list = new JsonArray([.. operations]);
        if (list.Count == 0) return [];
        var answer = await CallAsync("googleAds:mutate", new JsonObject { ["mutateOperations"] = list }, default);
        return (answer["mutateOperationResponses"] as JsonArray ?? [])
            .Select(r => (string?)r!.AsObject().FirstOrDefault().Value?["resourceName"] ?? "").ToList();
    }

    private async Task<JsonNode> CallAsync(string method, JsonObject body, CancellationToken ct)
    {
        var (ok, answer) = await google.PostAsync($"{ApiUrl}customers/{CustomerId}/{method}", Scope, body, ct);
        if (ok) return answer;

        logger.LogWarning("Google Ads refused {Method}: {Answer}", method, answer.ToJsonString());
        if (GoogleAdsErrors.Explain(answer) is { } reason) throw new ArgumentException(reason);
        throw new GoogleException("Google Ads зараз не відповідає. Спробуйте за кілька хвилин");
    }
}

public static class GoogleAdsErrors
{
    private static readonly Dictionary<string, string> Known = new()
    {
        ["DUPLICATE_CAMPAIGN_NAME"] = "Кампанія з такою назвою вже є",
        ["KEYWORD_HAS_INVALID_CHARS"] = "У ключових словах є недозволені символи",
        ["KEYWORD_TEXT_TOO_LONG"] = "Ключове слово задовге",
        ["KEYWORD_HAS_TOO_MANY_WORDS"] = "У ключовій фразі забагато слів, можна до 10",
        ["CUSTOMER_NOT_ENABLED"] = "Акаунт Google Ads ще не активний. Перевірте його на сайті Google Ads",
        ["USER_PERMISSION_DENIED"] = "Адмінка не має доступу до акаунта Google Ads",
        ["RESOURCE_EXHAUSTED"] = "На сьогодні вичерпано кількість запитів до Google Ads",
        ["POLICY_FINDING"] = "Текст не відповідає правилам реклами Google",
        ["POLICY_ERROR"] = "Текст не відповідає правилам реклами Google",
        ["TOO_LOW"] = "Сума замала",
        ["NON_MULTIPLE_OF_MINIMUM_CURRENCY_UNIT"] = "Сума має бути в цілих копійках",
    };

    /// <summary>What to tell the admin, or null when the trouble is not in the request.</summary>
    public static string? Explain(JsonNode answer)
    {
        var errors = (answer["error"]?["details"] as JsonArray ?? [])
            .SelectMany(d => d?["errors"] as JsonArray ?? []).OfType<JsonNode>().ToList();
        if (errors.Count == 0) return null;
        return "Google не прийняв: " + string.Join("; ", errors.Select(Text).Distinct().Take(5));
    }

    private static string Text(JsonNode error)
    {
        var code = (string?)(error["errorCode"] as JsonObject)?.FirstOrDefault().Value ?? "";
        var text = Known.GetValueOrDefault(code) ?? (string?)error["message"] ?? code;
        var about = (string?)error["trigger"]?["stringValue"];
        return string.IsNullOrEmpty(about) ? text : $"{text} («{about}»)";
    }
}
