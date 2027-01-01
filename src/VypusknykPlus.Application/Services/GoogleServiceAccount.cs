using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace VypusknykPlus.Application.Services;

/// <summary>Google does not answer or does not let us in. A request refused because of its contents is an ArgumentException.</summary>
public class GoogleException(string message, Exception? inner = null) : Exception(message, inner);

public interface IGoogleServiceAccount
{
    /// <summary>Sends JSON and returns the answer, a refusal too.</summary>
    Task<(bool Ok, JsonNode Answer)> PostAsync(string url, string scope, JsonObject body, CancellationToken ct = default);
}

/// <summary>
/// Signs in to Google as a service account: a user of the Google Ads account and an owner of the site in Search Console.
/// GoogleAds:Key is its JSON key in base64.
/// </summary>
public class GoogleServiceAccount(HttpClient http, IConfiguration config, IMemoryCache cache, ILogger<GoogleServiceAccount> logger) : IGoogleServiceAccount
{
    private const string TokenUrl = "https://oauth2.googleapis.com/token";

    private sealed record ServiceKey(string client_email, string private_key);

    public async Task<(bool Ok, JsonNode Answer)> PostAsync(string url, string scope, JsonObject body, CancellationToken ct = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(scope, ct));
        return await SendAsync(request, ct);
    }

    private async Task<string> TokenAsync(string scope, CancellationToken ct)
    {
        var cacheKey = "google-token:" + scope;
        if (cache.TryGetValue(cacheKey, out string? saved) && saved is not null) return saved;

        var key = ReadKey();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var unsigned = Encode(new { alg = "RS256", typ = "JWT" }) + "." + Encode(new { iss = key.client_email, scope, aud = TokenUrl, iat = now, exp = now + 3600 });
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
            throw new GoogleException("Google не прийняв ключ доступу");
        }
        return cache.Set(cacheKey, token, TimeSpan.FromMinutes(50));
    }

    private ServiceKey ReadKey()
    {
        if (config["GoogleAds:Key"] is not { Length: > 0 } packed) throw new GoogleException("Google ще не під'єднано");
        try
        {
            return JsonSerializer.Deserialize<ServiceKey>(Convert.FromBase64String(packed))!;
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            throw new GoogleException("Ключ доступу до Google на сервері пошкоджено", e);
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
            throw new GoogleException("Google зараз не відповідає. Спробуйте за кілька хвилин", e);
        }
    }

    private static string Encode(object value) => Base64(JsonSerializer.SerializeToUtf8Bytes(value));
    private static string Base64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
