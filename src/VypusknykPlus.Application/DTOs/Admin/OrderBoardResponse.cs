namespace VypusknykPlus.Application.DTOs.Admin;

public class OrderBoardColumn
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
    public bool IsFinal { get; set; }
    public List<OrderBoardCard> Orders { get; set; } = [];
}

public class OrderBoardCard
{
    public long Id { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string? City { get; set; }
    public string DeliveryMethodName { get; set; } = string.Empty;
    public decimal Total { get; set; }
    public decimal RequiredPrepayment { get; set; }
    public decimal PaidAmount { get; set; }
    public string? Comment { get; set; }
    /// <summary>Changing the status may write to the buyer.</summary>
    public bool HasEmail { get; set; }
    /// <summary>There is a waybill or a parcel number.</summary>
    public bool HasParcel { get; set; }
    /// <summary>The buyer comes for the order: there will be no parcel.</summary>
    public bool Pickup { get; set; }
    public List<OrderBoardItem> Items { get; set; } = [];
}

public class OrderBoardItem
{
    public string Name { get; set; } = string.Empty;
    public int Quantity { get; set; }
}
