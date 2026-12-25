using System.Text.Json;
using System.Text.Json.Nodes;

namespace VypusknykPlus.Application.Services;

/// <summary>DeliveryMethod.Settings is JSON that may hold a carrier API key. The key must never leave the server.</summary>
public static class DeliverySettings
{
    private const string ApiKeyField = "apiKey";

    public static string? GetApiKey(string? settings) =>
        Parse(settings)[ApiKeyField] is JsonValue v && v.TryGetValue<string>(out var key) && key.Length > 0 ? key : null;

    public static string WithoutApiKey(string? settings)
    {
        var json = Parse(settings);
        json.Remove(ApiKeyField);
        return json.ToJsonString();
    }

    /// <param name="newKey">null keeps the current key, an empty string removes it.</param>
    public static string Merge(string? incoming, string? current, string? newKey)
    {
        var json = Parse(incoming);
        json.Remove(ApiKeyField);
        var key = newKey is null ? GetApiKey(current) : newKey.Trim();
        if (!string.IsNullOrEmpty(key)) json[ApiKeyField] = key;
        return json.ToJsonString();
    }

    /// <summary>For the audit log: shows that a key is set, not its value.</summary>
    public static string Mask(string? settings)
    {
        var json = Parse(settings);
        if (json.ContainsKey(ApiKeyField)) json[ApiKeyField] = "***";
        return json.ToJsonString();
    }

    private static JsonObject Parse(string? settings)
    {
        try { return JsonNode.Parse(string.IsNullOrWhiteSpace(settings) ? "{}" : settings) as JsonObject ?? []; }
        catch (JsonException) { return []; }
    }
}
