using FluentValidation;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.DTOs.Admin;

public class SaveProductRequestValidator : AbstractValidator<SaveProductRequest>
{
    public SaveProductRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Вкажіть назву").MaximumLength(200).WithMessage("Назва довша за 200 символів");
        RuleFor(x => x.Description).NotNull().WithMessage("Опис має бути текстом").MaximumLength(2000).WithMessage("Опис довший за 2000 символів");
        RuleFor(x => x.Price).GreaterThan(0).WithMessage("Вкажіть ціну, більшу за 0").LessThan(1_000_000).WithMessage("Ціна завелика");
        RuleFor(x => x.MinOrder).InclusiveBetween(1, 10_000).WithMessage("Мінімальна кількість має бути від 1 до 10 000");
        RuleFor(x => x.Color).MaximumLength(50).WithMessage("Назва кольору задовга");
        RuleFor(x => x.Tags).NotNull().WithMessage("Теги мають бути списком")
            .Must(t => t is null || t.Length <= 30 && t.All(tag => tag is { Length: <= 50 })).WithMessage("Тегів може бути до 30, кожен до 50 символів");
        RuleFor(x => x.Sku).Cascade(CascadeMode.Stop).MaximumLength(40).WithMessage("Артикул довший за 40 символів")
            .Matches(@"^\s*[\p{L}\d][\p{L}\d ._/-]*$").When(x => !string.IsNullOrWhiteSpace(x.Sku)).WithMessage("Артикул може мати лише літери, цифри, пробіл і знаки . _ / -");
        RuleFor(x => x.Availability).Must(a => a is null || ProductAvailability.Labels.ContainsKey(a)).WithMessage("Невідома наявність");
        RuleFor(x => x.VariantGroup).MaximumLength(100).WithMessage("Назва групи варіантів довша за 100 символів");
        When(x => x.Package is not null, () =>
        {
            RuleFor(x => x.Package!.WeightGrams).InclusiveBetween(1, 30_000).WithMessage("Вага має бути від 1 до 30 000 г");
            RuleFor(x => x.Package!.LengthCm).InclusiveBetween(0.1m, 120).WithMessage("Довжина пакування має бути від 0,1 до 120 см");
            RuleFor(x => x.Package!.WidthCm).InclusiveBetween(0.1m, 120).WithMessage("Ширина пакування має бути від 0,1 до 120 см");
            RuleFor(x => x.Package!.HeightCm).InclusiveBetween(0.1m, 120).WithMessage("Висота пакування має бути від 0,1 до 120 см");
        });
    }
}
