namespace VypusknykPlus.Application.DTOs.Admin;

public class OrderPaymentResponse
{
    public long Id { get; set; }
    public decimal Amount { get; set; }
    public DateOnly PaidOn { get; set; }
    public string? Note { get; set; }
    public string AdminName { get; set; } = string.Empty;
}

public class CustomerEmailResponse
{
    /// <summary>confirmation, production, shipped or payment:{id}</summary>
    public string Kind { get; set; } = string.Empty;
    public DateTime SentAt { get; set; }
}

public class AddOrderPaymentRequest
{
    /// <summary>E-mail the buyer that the money came.</summary>
    public bool NotifyCustomer { get; set; }
    public decimal Amount { get; set; }
    public DateOnly PaidOn { get; set; }
    public string? Note { get; set; }
}
