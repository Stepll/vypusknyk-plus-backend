namespace VypusknykPlus.Application.DTOs.Admin;

public class WaybillResponse
{
    public string Number { get; set; } = string.Empty;
    public decimal DeliveryCost { get; set; }
    public bool SenderPays { get; set; }
    public decimal Afterpayment { get; set; }
    public string? EstimatedDelivery { get; set; }
    public int StatusCode { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime? StatusUpdatedAt { get; set; }
    public DateTime? CustomerNotifiedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CreateWaybillRequest
{
    public string LastName { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string? MiddleName { get; set; }
    public string Phone { get; set; } = string.Empty;

    public Guid CityRef { get; set; }
    public Guid WarehouseRef { get; set; }
    public string City { get; set; } = string.Empty;
    public string Warehouse { get; set; } = string.Empty;

    public decimal Weight { get; set; }
    public int Length { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Who pays for delivery; empty means as promised in the order.</summary>
    public bool? SenderPays { get; set; }
    /// <summary>0 means nothing to collect.</summary>
    public decimal Afterpayment { get; set; }
    public decimal DeclaredValue { get; set; }
    public string Description { get; set; } = string.Empty;
}
