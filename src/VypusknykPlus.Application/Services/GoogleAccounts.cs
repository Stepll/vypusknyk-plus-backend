using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace VypusknykPlus.Application.Services;

public record GoogleAccount(string Id, string Email, string? Name);

public interface IGoogleAccounts
{
    /// <summary>The owner of an access token. Throws when the token was not issued for this shop or the e-mail is not confirmed.</summary>
    Task<GoogleAccount> GetAsync(string accessToken);
}

public class GoogleAccounts(HttpClient http, IConfiguration config, ILogger<GoogleAccounts> logger) : IGoogleAccounts
{
    public async Task<GoogleAccount> GetAsync(string accessToken)
    {
        var clientId = config["Google:ClientId"];
        if (string.IsNullOrWhiteSpace(clientId))
        {
            logger.LogWarning("Google sign-in refused: Google:ClientId is not set");
            throw new ArgumentException("Вхід через Google зараз недоступний");
        }

        if (string.IsNullOrWhiteSpace(accessToken)) throw Refused();

        // Any site can get a Google token of its visitor, so a token made for another site must not open an account here
        var token = await ReadAsync<TokenInfo>(new HttpRequestMessage(HttpMethod.Get,
            "https://oauth2.googleapis.com/tokeninfo?access_token=" + Uri.EscapeDataString(accessToken)));
        if (token.Audience != clientId)
        {
            logger.LogWarning("Google sign-in refused: the token was issued for {Audience}", token.Audience);
            throw Refused();
        }

        var request = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v3/userinfo");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var user = await ReadAsync<UserInfo>(request);

        if (string.IsNullOrEmpty(user.Id) || user.Id != token.UserId) throw Refused();
        if (string.IsNullOrEmpty(user.Email) || !user.EmailVerified)
            throw new UnauthorizedAccessException("Google не підтвердив email цього акаунта");

        return new GoogleAccount(user.Id, user.Email, user.Name);
    }

    private async Task<T> ReadAsync<T>(HttpRequestMessage request)
    {
        try
        {
            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<T>() is { } value) return value;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            // Only the type: the message or address could contain the token
            logger.LogWarning("Google did not answer: {Error}", e.GetType().Name);
        }
        throw Refused();
    }

    private static UnauthorizedAccessException Refused() => new("Не вдалося увійти через Google. Спробуйте ще раз");

    private class TokenInfo
    {
        [JsonPropertyName("aud")] public string? Audience { get; set; }
        [JsonPropertyName("sub")] public string? UserId { get; set; }
    }

    private class UserInfo
    {
        [JsonPropertyName("sub")] public string? Id { get; set; }
        [JsonPropertyName("email")] public string? Email { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("email_verified")] public bool EmailVerified { get; set; }
    }
}
