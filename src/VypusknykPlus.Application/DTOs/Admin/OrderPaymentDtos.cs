namespace VypusknykPlus.Application.DTOs.Admin;

public class OrderPaymentResponse
{
    public long Id { get; set; }
    public decimal Amount { get; set; }
    public DateOnly PaidOn { get; set; }
    public string? Note { get; set; }
    public string AdminName { get; set; } = string.Empty;
}

public class AddOrderPaymentRequest
{
    public decimal Amount { get; set; }
    public DateOnly PaidOn { get; set; }
    public string? Note { get; set; }
}
