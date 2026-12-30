using FluentValidation;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.DTOs.Account;

/// <param name="Saved">False when it is only a suggestion from the last order.</param>
public record SavedDeliveryResponse(SavedDelivery Delivery, bool Saved);

public class SaveDeliveryRequest
{
    public CreateOrderRecipientRequest Recipient { get; set; } = new();
    public CreateOrderDeliveryRequest Delivery { get; set; } = new();
    public Guid? SettlementRef { get; set; }
}

/// <summary>The same rules as in the checkout, otherwise a saved address could not be ordered to.</summary>
public class SaveDeliveryRequestValidator : AbstractValidator<SaveDeliveryRequest>
{
    public SaveDeliveryRequestValidator()
    {
        RuleFor(x => x.Recipient).NotNull().SetValidator(new CreateOrderRecipientRequestValidator());
        RuleFor(x => x.Delivery).NotNull().SetValidator(new CreateOrderDeliveryRequestValidator());
    }
}
