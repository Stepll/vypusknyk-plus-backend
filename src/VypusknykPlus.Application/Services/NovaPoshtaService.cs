using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using VypusknykPlus.Application.Data;

namespace VypusknykPlus.Application.Services;

public record NovaPoshtaCity(string Ref, string Name);

/// <param name="CityRef">City code a waybill needs; not the same as the settlement code used for the search.</param>
public record NovaPoshtaWarehouse(string Ref, string CityRef, string Name);

public class NovaPoshtaException(string message, Exception? inner = null) : Exception(message, inner);

public interface INovaPoshtaService
{
    Task<List<NovaPoshtaCity>> SearchCitiesAsync(string search, CancellationToken ct = default);
    Task<List<NovaPoshtaWarehouse>> SearchWarehousesAsync(Guid settlementRef, string? search, CancellationToken ct = default);
}

public class NovaPoshtaService(HttpClient http, AppDbContext db, IMemoryCache cache) : INovaPoshtaService
{
    public const string ApiUrl = "https://api.novaposhta.ua/v2.0/json/";
    private const string Slug = "nova-poshta";
    private const int MaxSearchLength = 60;
    private static readonly TimeSpan CacheFor = TimeSpan.FromHours(1);

    public async Task<List<NovaPoshtaCity>> SearchCitiesAsync(string search, CancellationToken ct = default)
    {
        search = Normalize(search);
        if (search.Length < 2) return [];

        return await CachedAsync($"np:city:{search}", async () =>
        {
            var data = await CallAsync("searchSettlements", new { CityName = search, Limit = 20 }, ct);
            return data.EnumerateArray()
                .SelectMany(d => d.TryGetProperty("Addresses", out var a) ? a.EnumerateArray() : [])
                .Where(a => a.GetProperty("Warehouses").GetInt32() > 0)
                .Select(a => new NovaPoshtaCity(Text(a, "Ref"), Text(a, "Present")))
                .ToList();
        });
    }

    public async Task<List<NovaPoshtaWarehouse>> SearchWarehousesAsync(Guid settlementRef, string? search, CancellationToken ct = default)
    {
        search = Normalize(search);

        return await CachedAsync($"np:wh:{settlementRef}:{search}", async () =>
        {
            var data = await CallAsync("getWarehouses", new { SettlementRef = settlementRef, FindByString = search, Limit = 50 }, ct);
            return data.EnumerateArray()
                // DropOff points only accept parcels, nobody can collect an order there
                .Where(w => Text(w, "CategoryOfWarehouse") != "DropOff" && Text(w, "DenyToSelect") != "1")
                .Select(w => new NovaPoshtaWarehouse(Text(w, "Ref"), Text(w, "CityRef"), Text(w, "Description")))
                .ToList();
        });
    }

    private async Task<T> CachedAsync<T>(string key, Func<Task<T>> load)
    {
        if (cache.TryGetValue(key, out T? cached)) return cached!;
        var value = await load();
        return cache.Set(key, value, CacheFor);
    }

    private async Task<JsonElement> CallAsync(string method, object properties, CancellationToken ct)
    {
        var settings = await db.DeliveryMethods.Where(m => m.Slug == Slug).Select(m => m.Settings).FirstOrDefaultAsync(ct);

        try
        {
            using var response = await http.PostAsJsonAsync(ApiUrl, new
            {
                apiKey = DeliverySettings.GetApiKey(settings) ?? "",
                modelName = "Address",
                calledMethod = method,
                methodProperties = properties,
            }, new JsonSerializerOptions(), ct);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (!json.GetProperty("success").GetBoolean())
                throw new NovaPoshtaException($"Нова Пошта: {json.GetProperty("errors")}");
            return json.GetProperty("data");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new NovaPoshtaException("Нова Пошта не відповідає", ex);
        }
    }

    private static string Normalize(string? s)
    {
        s = (s ?? "").Trim().ToLowerInvariant();
        return s.Length > MaxSearchLength ? s[..MaxSearchLength] : s;
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ToString() : "";
}
