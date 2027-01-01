using FluentValidation;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Application.DTOs.Orders;

public class CreateOrderItemRequestValidator : AbstractValidator<CreateOrderItemRequest>
{
    public CreateOrderItemRequestValidator()
    {
        RuleFor(x => x.ProductId)
            .GreaterThan(0).WithMessage("Невалідний ProductId")
            .When(x => x.ProductId.HasValue);

        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("Назва товару обов'язкова")
            .MaximumLength(200);

        RuleFor(x => x.Qty)
            .GreaterThan(0).WithMessage("Кількість має бути більше 0")
            .LessThanOrEqualTo(100_000).WithMessage("Завелика кількість");

        RuleFor(x => x.Price)
            .GreaterThan(0).WithMessage("Ціна має бути більше 0");

        RuleFor(x => x).Custom((item, context) =>
        {
            if (BuyerData.TooLong(item) is { } problem) context.AddFailure("Items", $"«{item.Name}»: {problem}");
        });
    }
}

public class CreateOrderDeliveryRequestValidator : AbstractValidator<CreateOrderDeliveryRequest>
{
    private static readonly string[] ValidMethods = ["nova-poshta", "ukrposhta", Pickup.Slug];

    public CreateOrderDeliveryRequestValidator()
    {
        RuleFor(x => x.Method)
            .NotEmpty().WithMessage("Метод доставки обов'язковий")
            .Must(m => ValidMethods.Contains(m))
            .WithMessage("Метод доставки має бути 'nova-poshta', 'ukrposhta' або 'pickup'");

        RuleFor(x => x.City)
            .NotEmpty().WithMessage("Вкажіть місто")
            .MaximumLength(200)
            .When(x => x.Method == "nova-poshta");

        RuleFor(x => x.City)
            .MaximumLength(200)
            .When(x => x.Method == "ukrposhta");

        RuleFor(x => x.Warehouse)
            .NotEmpty().WithMessage("Вкажіть відділення або поштомат")
            .MaximumLength(200)
            .When(x => x.Method == "nova-poshta");

        RuleFor(x => x.PostalCode)
            .NotEmpty().WithMessage("Вкажіть поштовий індекс")
            .Matches(@"^\d{5}$").WithMessage("Поштовий індекс має бути 5-значним")
            .When(x => x.Method == "ukrposhta");
    }
}

public class CreateOrderRecipientRequestValidator : AbstractValidator<CreateOrderRecipientRequest>
{
    public CreateOrderRecipientRequestValidator()
    {
        RuleFor(x => x.FullName)
            .NotEmpty().WithMessage("Вкажіть ПІБ")
            .MaximumLength(PersonName.MaxLength).WithMessage("ПІБ задовге")
            .Must(PersonName.IsSafe).WithMessage(PersonName.FormatMessage);

        RuleFor(x => x.Phone)
            .NotEmpty().WithMessage("Вкажіть номер телефону")
            .Must(PhoneNumber.IsValid).WithMessage(PhoneNumber.FormatMessage);
    }
}

public class CreateOrderRequestValidator : AbstractValidator<CreateOrderRequest>
{
    public CreateOrderRequestValidator()
    {
        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("Замовлення має містити хоча б один товар")
            .Must(items => items is null || items.Count <= BuyerData.MaxItems).WithMessage($"В одному замовленні може бути до {BuyerData.MaxItems} позицій");

        RuleForEach(x => x.Items)
            .SetValidator(new CreateOrderItemRequestValidator());

        RuleFor(x => x.Delivery)
            .NotNull().WithMessage("Інформація про доставку обов'язкова")
            .SetValidator(new CreateOrderDeliveryRequestValidator());

        RuleFor(x => x.Recipient)
            .NotNull().WithMessage("Інформація про отримувача обов'язкова")
            .SetValidator(new CreateOrderRecipientRequestValidator());

        RuleFor(x => x.Payment)
            .NotEmpty().WithMessage("Метод оплати обов'язковий");

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("Невалідний email")
            .MaximumLength(256)
            .When(x => !string.IsNullOrEmpty(x.Email));

        RuleFor(x => x.Comment)
            .MaximumLength(1000);

        RuleFor(x => x.GuestToken)
            .MaximumLength(200);
    }
}

public class UpdateOrderDraftRequestValidator : AbstractValidator<UpdateOrderDraftRequest>
{
    public UpdateOrderDraftRequestValidator()
    {
        RuleFor(x => x.Content).NotNull().SetValidator(new CreateOrderRequestValidator());
    }
}
