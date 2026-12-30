using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace VypusknykPlus.Application.Services;

public interface IHumanCheck
{
    /// <summary>False until Turnstile:SecretKey is set: nothing is checked then.</summary>
    bool IsOn { get; }
    Task<bool> PassedAsync(string token, string? ip, CancellationToken ct = default);
}

/// <summary>Cloudflare Turnstile: the shop page gets a token from the widget, a token works once and for 5 minutes.</summary>
public class HumanCheck(HttpClient http, IConfiguration config, ILogger<HumanCheck> logger) : IHumanCheck
{
    /// <summary>These answers are about our key or Cloudflare itself, not about the visitor.</summary>
    private static readonly string[] NotTheVisitor = ["missing-input-secret", "invalid-input-secret", "internal-error", "bad-request"];

    private string? Secret => config["Turnstile:SecretKey"];

    public bool IsOn => !string.IsNullOrWhiteSpace(Secret);

    public async Task<bool> PassedAsync(string token, string? ip, CancellationToken ct = default)
    {
        if (!IsOn) return true;

        var form = new Dictionary<string, string> { ["secret"] = Secret!, ["response"] = token };
        if (ip is not null) form["remoteip"] = ip;
        try
        {
            using var response = await http.PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify", new FormUrlEncodedContent(form), ct);
            if (await response.Content.ReadFromJsonAsync<Answer>(ct) is { } answer)
            {
                if (answer.Success) return true;
                if (!answer.Errors.Any(NotTheVisitor.Contains)) return false;
                logger.LogError("Turnstile does not work, sign-in goes on without it: {Errors}", string.Join(", ", answer.Errors));
                return true;
            }
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogError("Turnstile did not answer, sign-in goes on without it: {Error}", e.GetType().Name);
        }
        // Buyers must be able to sign in when Cloudflare is down, the limits on attempts still work
        return true;
    }

    private class Answer
    {
        [JsonPropertyName("success")] public bool Success { get; set; }
        [JsonPropertyName("error-codes")] public string[] Errors { get; set; } = [];
    }
}
