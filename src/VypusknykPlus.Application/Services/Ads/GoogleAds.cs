using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace VypusknykPlus.Application.Services.Ads;

/// <summary>Google Ads does not answer or does not let us in. A request refused because of its contents is an ArgumentException.</summary>
public class GoogleAdsException(string message, Exception? inner = null) : Exception(message, inner);

public interface IGoogleAds
{
    string CustomerId { get; }
    /// <summary>Rows of a GAQL query. Google leaves out empty fields and sends whole numbers as strings.</summary>
    Task<List<JsonNode>> SearchAsync(string query, CancellationToken ct = default);
    /// <summary>All operations or none. Returns the resource names in the same order.</summary>
    Task<List<string>> MutateAsync(IEnumerable<JsonObject> operations);
}

/// <summary>
/// REST API of Google Ads. Signs in as a service account, which is added to the Google Ads account as a user.
/// GoogleAds:Key is its JSON key in base64, GoogleAds:CustomerId is the number of the account without dashes.
/// </summary>
public class GoogleAds(HttpClient http, IConfiguration config, IMemoryCache cache, ILogger<GoogleAds> logger) : IGoogleAds
{
    // Every version works for about a year: v26 until November 2027, https://developers.google.com/google-ads/api/docs/sunset-dates
    public const string ApiUrl = "https://googleads.googleapis.com/v26/";
    private const string TokenUrl = "https://oauth2.googleapis.com/token";

    private sealed record ServiceKey(string client_email, string private_key);

    public string CustomerId => config["GoogleAds:CustomerId"] is { Length: > 0 } id ? id.Replace("-", "") : throw NotConnected();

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
        var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiUrl}customers/{CustomerId}/{method}") { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(ct));
        var (ok, answer) = await SendAsync(request, ct);
        if (ok) return answer;

        logger.LogWarning("Google Ads refused {Method}: {Answer}", method, answer.ToJsonString());
        if (GoogleAdsErrors.Explain(answer) is { } reason) throw new ArgumentException(reason);
        throw new GoogleAdsException("Google Ads зараз не відповідає. Спробуйте за кілька хвилин");
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        if (cache.TryGetValue("google-ads-token", out string? saved) && saved is not null) return saved;

        var key = ReadKey();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var unsigned = Encode(new { alg = "RS256", typ = "JWT" }) + "." + Encode(new
        {
            iss = key.client_email, scope = "https://www.googleapis.com/auth/adwords", aud = TokenUrl, iat = now, exp = now + 3600,
        });
        using var rsa = RSA.Create();
        rsa.ImportFromPem(key.private_key);
        var signature = Base64(rsa.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

        var (ok, answer) = await SendAsync(new HttpRequestMessage(HttpMethod.Post, TokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer", ["assertion"] = $"{unsigned}.{signature}",
            }),
        }, ct);
        if (!ok || (string?)answer["access_token"] is not { Length: > 0 } token)
        {
            logger.LogError("Google refused the key of the service account: {Error}", (string?)answer["error"]);
            throw new GoogleAdsException("Google не прийняв ключ доступу до реклами");
        }
        return cache.Set("google-ads-token", token, TimeSpan.FromMinutes(50));
    }

    private ServiceKey ReadKey()
    {
        if (config["GoogleAds:Key"] is not { Length: > 0 } packed) throw NotConnected();
        try
        {
            return JsonSerializer.Deserialize<ServiceKey>(Convert.FromBase64String(packed))!;
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            throw new GoogleAdsException("Ключ доступу до реклами на сервері пошкоджено", e);
        }
    }

    private async Task<(bool Ok, JsonNode Answer)> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            using var response = await http.SendAsync(request, ct);
            return (response.IsSuccessStatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) ?? new JsonObject());
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new GoogleAdsException("Google Ads зараз не відповідає. Спробуйте за кілька хвилин", e);
        }
    }

    private static GoogleAdsException NotConnected() => new("Рекламу Google ще не під'єднано");
    private static string Encode(object value) => Base64(JsonSerializer.SerializeToUtf8Bytes(value));
    private static string Base64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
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
