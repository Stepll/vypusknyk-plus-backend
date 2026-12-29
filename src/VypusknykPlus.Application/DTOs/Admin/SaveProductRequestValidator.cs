using FluentValidation;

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
    }
}
