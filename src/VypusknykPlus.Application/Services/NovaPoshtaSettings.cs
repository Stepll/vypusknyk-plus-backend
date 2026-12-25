using System.Text.Json;

namespace VypusknykPlus.Application.Services;

/// <summary>Sender details from DeliveryMethod.Settings; edited in the admin panel, defaults set by a migration.</summary>
public class NovaPoshtaSettings
{
    /// <summary>Nova Poshta money transfer (Money) or a contract with payment to a business account (Control).</summary>
    public const string AfterpaymentControl = "control";

    public NovaPoshtaSender Sender { get; set; } = new();
    public string Afterpayment { get; set; } = "money";

    public static NovaPoshtaSettings Parse(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<NovaPoshtaSettings>(string.IsNullOrWhiteSpace(json) ? "{}" : json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
        }
        catch (JsonException) { return new(); }
    }
}

public class NovaPoshtaSender
{
    public string? CityRef { get; set; }
    public string? WarehouseRef { get; set; }
    /// <summary>Optional: which sender of the Nova Poshta account to use when it has several.</summary>
    public string? CounterpartyRef { get; set; }
}
