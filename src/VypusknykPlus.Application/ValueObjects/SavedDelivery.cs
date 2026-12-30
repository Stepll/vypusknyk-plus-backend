namespace VypusknykPlus.Application.ValueObjects;

/// <summary>Where and to whom the buyer usually orders, to fill in the checkout.</summary>
public record SavedDelivery
{
    public string FullName { get; init; } = string.Empty;
    public string Phone { get; init; } = string.Empty;
    /// <summary>Slug of the delivery method.</summary>
    public string Method { get; init; } = string.Empty;
    public string? City { get; init; }
    /// <summary>Nova Poshta code by which the shop looks for branches. Orders do not keep it.</summary>
    public string? SettlementRef { get; init; }
    public string? CityRef { get; init; }
    public string? Warehouse { get; init; }
    public string? WarehouseRef { get; init; }
    public string? PostalCode { get; init; }
}
