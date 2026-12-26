using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;

namespace VypusknykPlus.Application.Services;

public record NovaPoshtaCity(string Ref, string Name);

/// <param name="CityRef">City code a waybill needs; not the same as the settlement code used for the search.</param>
public record NovaPoshtaWarehouse(string Ref, string CityRef, string Name);

public record NovaPoshtaSenderInfo(string Ref, string Name, string ContactRef, string ContactName, string Phone);
/// <param name="MoneyTransfer">Fee for sending the collected money; 0 when there is nothing to collect.</param>
public record NovaPoshtaPrice(decimal Delivery, decimal MoneyTransfer);
public record NovaPoshtaCreated(string Ref, string Number, decimal Cost, string EstimatedDelivery);
public record NovaPoshtaStatus(string Number, int Code, string Text);

public class NovaPoshtaException(string message, Exception? inner = null) : Exception(message, inner);

public interface INovaPoshtaService
{
    Task<List<NovaPoshtaCity>> SearchCitiesAsync(string search, CancellationToken ct = default);
    Task<List<NovaPoshtaWarehouse>> SearchWarehousesAsync(Guid settlementRef, string? search, CancellationToken ct = default);
    /// <summary>Estimate for a typical parcel, paid by the buyer on delivery.</summary>
    Task<NovaPoshtaPrice> GetPriceAsync(Guid cityRef, decimal amount, decimal afterpayment, bool postomat, CancellationToken ct = default);
    Task<List<NovaPoshtaSenderInfo>> GetSendersAsync(CancellationToken ct = default);
    Task<NovaPoshtaCreated> CreateWaybillAsync(CreateWaybillRequest request, string orderNumber);
    Task DeleteWaybillAsync(string documentRef);
    Task<byte[]> GetLabelAsync(string number);
    Task<List<NovaPoshtaStatus>> TrackAsync(IReadOnlyCollection<string> numbers, CancellationToken ct = default);
}

public class NovaPoshtaService(HttpClient http, AppDbContext db, IMemoryCache cache) : INovaPoshtaService
{
    public const string ApiUrl = "https://api.novaposhta.ua/v2.0/json/";
    private const string LabelUrl = "https://my.novaposhta.ua/orders/printMarking100x100";
    private const string Slug = "nova-poshta";
    private const string TypicalWeight = "2";
    private static readonly TimeZoneInfo Kyiv =
        // Newer systems have only the new name, older ones only the old one
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Kyiv", out var zone) ? zone : TimeZoneInfo.FindSystemTimeZoneById("Europe/Kiev");
    private static readonly TimeSpan CacheFor = TimeSpan.FromHours(1);

    public async Task<List<NovaPoshtaCity>> SearchCitiesAsync(string search, CancellationToken ct = default)
    {
        search = NovaPoshtaSearch.City(search);
        if (search.Length < 2) return [];

        return await CachedAsync($"np:city:{search}", async () =>
        {
            var data = await CallAsync("Address", "searchSettlements", new { CityName = search, Limit = 20 }, ct);
            return data.EnumerateArray()
                .SelectMany(d => d.TryGetProperty("Addresses", out var a) ? a.EnumerateArray() : [])
                .Where(a => a.GetProperty("Warehouses").GetInt32() > 0)
                .Select(a => new NovaPoshtaCity(Text(a, "Ref"), Text(a, "Present")))
                .ToList();
        });
    }

    public async Task<List<NovaPoshtaWarehouse>> SearchWarehousesAsync(Guid settlementRef, string? search, CancellationToken ct = default)
    {
        search = NovaPoshtaSearch.Warehouse(search);

        return await CachedAsync($"np:wh:{settlementRef}:{search}", async () =>
        {
            var data = await CallAsync("Address", "getWarehouses", new { SettlementRef = settlementRef, FindByString = search, Limit = 50 }, ct);
            return data.EnumerateArray()
                // DropOff points only accept parcels, nobody can collect an order there
                .Where(w => Text(w, "CategoryOfWarehouse") != "DropOff" && Text(w, "DenyToSelect") != "1")
                .Select(w => new NovaPoshtaWarehouse(Text(w, "Ref"), Text(w, "CityRef"), Text(w, "Description")))
                .ToList();
        });
    }

    public async Task<NovaPoshtaPrice> GetPriceAsync(Guid cityRef, decimal amount, decimal afterpayment, bool postomat, CancellationToken ct = default)
    {
        if (amount is < 1 or > 500_000 || afterpayment < 0 || afterpayment > amount) throw new ArgumentException("Некоректна сума замовлення");
        var settings = NovaPoshtaSettings.Parse(await LoadSettingsAsync(ct));
        if (string.IsNullOrEmpty(settings.Sender.CityRef)) throw new ArgumentException("Не вказано відділення відправника");

        var cost = Number(Math.Ceiling(amount));
        // With payment control the fee is set by the contract, the buyer does not pay for a transfer
        var transfer = settings.Afterpayment == NovaPoshtaSettings.AfterpaymentControl ? 0 : Math.Ceiling(afterpayment);

        return await CachedAsync($"np:price:{settings.Sender.CityRef}:{cityRef}:{cost}:{transfer}:{postomat}", async () =>
        {
            var properties = new Dictionary<string, object>
            {
                ["CitySender"] = settings.Sender.CityRef,
                ["CityRecipient"] = cityRef.ToString(),
                ["Weight"] = TypicalWeight,
                ["ServiceType"] = postomat ? "WarehousePostomat" : "WarehouseWarehouse",
                ["Cost"] = cost,
                ["CargoType"] = "Parcel",
                ["SeatsAmount"] = "1",
            };
            if (transfer > 0) properties["RedeliveryCalculate"] = new { CargoType = "Money", Amount = Number(transfer) };

            var price = (await CallAsync("InternetDocument", "getDocumentPrice", properties, ct)).EnumerateArray().First();
            return new NovaPoshtaPrice(Money(price, "Cost"), Money(price, "CostRedelivery"));
        });
    }

    public async Task<List<NovaPoshtaSenderInfo>> GetSendersAsync(CancellationToken ct = default)
    {
        await RequireKeyAsync(ct);
        var senders = await CallAsync("Counterparty", "getCounterparties", new { CounterpartyProperty = "Sender", Page = "1" }, ct);
        var result = new List<NovaPoshtaSenderInfo>();
        foreach (var s in senders.EnumerateArray())
        {
            var contacts = await CallAsync("Counterparty", "getCounterpartyContactPersons", new { Ref = Text(s, "Ref"), Page = "1" }, ct);
            result.AddRange(contacts.EnumerateArray().Take(1).Select(c => new NovaPoshtaSenderInfo(
                Text(s, "Ref"), $"{Text(s, "OwnershipFormDescription")} {Text(s, "Description")}".Trim(),
                Text(c, "Ref"), Text(c, "Description"), Text(c, "Phones"))));
        }
        return result;
    }

    public async Task<NovaPoshtaCreated> CreateWaybillAsync(CreateWaybillRequest r, string orderNumber)
    {
        var settings = NovaPoshtaSettings.Parse(await LoadSettingsAsync());
        if (string.IsNullOrEmpty(settings.Sender.CityRef) || string.IsNullOrEmpty(settings.Sender.WarehouseRef))
            throw new ArgumentException("Вкажіть відділення відправника в налаштуваннях Нової Пошти");

        var senders = await GetSendersAsync();
        var sender = string.IsNullOrEmpty(settings.Sender.CounterpartyRef)
            ? senders.FirstOrDefault()
            : senders.FirstOrDefault(s => s.Ref == settings.Sender.CounterpartyRef);
        if (sender is null) throw new ArgumentException("У кабінеті Нової Пошти не знайдено відправника");

        var phone = r.Phone.TrimStart('+');
        var recipient = (await CallAsync("Counterparty", "save", new
        {
            FirstName = r.FirstName.Trim(),
            MiddleName = r.MiddleName?.Trim() ?? "",
            LastName = r.LastName.Trim(),
            Phone = phone,
            Email = "",
            CounterpartyType = "PrivatePerson",
            CounterpartyProperty = "Recipient",
        }, default)).EnumerateArray().First();
        var contact = recipient.GetProperty("ContactPerson").GetProperty("data").EnumerateArray().First();

        var weight = Number(r.Weight);
        var afterpayment = Number(r.Afterpayment);
        var properties = new Dictionary<string, object>
        {
            ["PayerType"] = r.SenderPays == true ? "Sender" : "Recipient",
            ["PaymentMethod"] = "Cash",
            ["DateTime"] = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Kyiv).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
            ["CargoType"] = "Parcel",
            ["ServiceType"] = r.Warehouse.Contains("поштомат", StringComparison.OrdinalIgnoreCase) ? "WarehousePostomat" : "WarehouseWarehouse",
            ["SeatsAmount"] = "1",
            ["Weight"] = weight,
            // Parcel lockers require the size of the parcel
            ["OptionsSeat"] = new[]
            {
                new
                {
                    volumetricLength = r.Length.ToString(CultureInfo.InvariantCulture),
                    volumetricWidth = r.Width.ToString(CultureInfo.InvariantCulture),
                    volumetricHeight = r.Height.ToString(CultureInfo.InvariantCulture),
                    weight,
                },
            },
            ["Description"] = r.Description.Trim(),
            ["Cost"] = Number(Math.Ceiling(r.DeclaredValue)),
            ["InfoRegClientBarcodes"] = orderNumber,
            ["CitySender"] = settings.Sender.CityRef,
            ["Sender"] = sender.Ref,
            ["SenderAddress"] = settings.Sender.WarehouseRef,
            ["ContactSender"] = sender.ContactRef,
            ["SendersPhone"] = sender.Phone,
            ["CityRecipient"] = r.CityRef.ToString(),
            ["Recipient"] = Text(recipient, "Ref"),
            ["RecipientAddress"] = r.WarehouseRef.ToString(),
            ["ContactRecipient"] = Text(contact, "Ref"),
            ["RecipientsPhone"] = phone,
        };
        if (r.Afterpayment > 0)
        {
            if (settings.Afterpayment == NovaPoshtaSettings.AfterpaymentControl)
                properties["AfterpaymentOnGoodsCost"] = afterpayment;
            else
                properties["BackwardDeliveryData"] = new[] { new { PayerType = "Recipient", CargoType = "Money", RedeliveryString = afterpayment } };
        }

        var doc = (await CallAsync("InternetDocument", "save", properties, default)).EnumerateArray().First();
        return new NovaPoshtaCreated(Text(doc, "Ref"), Text(doc, "IntDocNumber"), Money(doc, "CostOnSite"), Text(doc, "EstimatedDeliveryDate"));
    }

    public async Task DeleteWaybillAsync(string documentRef)
    {
        await RequireKeyAsync();
        await CallAsync("InternetDocument", "delete", new { DocumentRefs = documentRef }, default);
    }

    public async Task<byte[]> GetLabelAsync(string number)
    {
        var key = await RequireKeyAsync();
        try
        {
            var pdf = await http.GetByteArrayAsync($"{LabelUrl}/orders[]/{number}/type/pdf/apiKey/{key}");
            // On an error the site answers with a web page instead of a file
            return pdf.AsSpan().StartsWith("%PDF"u8) ? pdf : throw new NovaPoshtaException("Нова Пошта не повернула етикетку. Спробуйте пізніше");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new NovaPoshtaException("Нова Пошта не відповідає", ex);
        }
    }

    public async Task<List<NovaPoshtaStatus>> TrackAsync(IReadOnlyCollection<string> numbers, CancellationToken ct = default)
    {
        var data = await CallAsync("TrackingDocument", "getStatusDocuments",
            new { Documents = numbers.Select(n => new { DocumentNumber = n, Phone = "" }).ToArray() }, ct);
        return data.EnumerateArray()
            .Where(d => int.TryParse(Text(d, "StatusCode"), out _))
            .Select(d => new NovaPoshtaStatus(Text(d, "Number"), int.Parse(Text(d, "StatusCode")), Text(d, "Status")))
            .ToList();
    }

    private Task<string?> LoadSettingsAsync(CancellationToken ct = default) =>
        db.DeliveryMethods.Where(m => m.Slug == Slug).Select(m => m.Settings).FirstOrDefaultAsync(ct);

    private async Task<string> RequireKeyAsync(CancellationToken ct = default) =>
        DeliverySettings.GetApiKey(await LoadSettingsAsync(ct))
        ?? throw new ArgumentException("Додайте API-ключ Нової Пошти: Налаштування → Методи доставки → Нова Пошта");

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private async Task<T> CachedAsync<T>(string key, Func<Task<T>> load)
    {
        if (cache.TryGetValue(key, out T? cached)) return cached!;
        var value = await load();
        return cache.Set(key, value, CacheFor);
    }

    private async Task<JsonElement> CallAsync(string model, string method, object properties, CancellationToken ct)
    {
        var settings = await LoadSettingsAsync(ct);

        try
        {
            using var response = await http.PostAsJsonAsync(ApiUrl, new
            {
                apiKey = DeliverySettings.GetApiKey(settings) ?? "",
                modelName = model,
                calledMethod = method,
                methodProperties = properties,
            }, new JsonSerializerOptions(), ct);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (!json.GetProperty("success").GetBoolean())
                throw new NovaPoshtaException($"Нова Пошта: {string.Join("; ", json.GetProperty("errors").EnumerateArray())}");
            return json.GetProperty("data");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new NovaPoshtaException("Нова Пошта не відповідає", ex);
        }
    }

    private static decimal Money(JsonElement e, string name) =>
        decimal.TryParse(Text(e, name), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ToString() : "";
}
