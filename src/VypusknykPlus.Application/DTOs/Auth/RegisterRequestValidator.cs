using FluentValidation;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Application.DTOs.Auth;

public class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty().WithMessage("Email обов'язковий")
            .EmailAddress().WithMessage("Невалідний email")
            .MaximumLength(256);

        RuleFor(x => x.Password)
            .NotEmpty().WithMessage("Пароль обов'язковий")
            .MinimumLength(8).WithMessage("Пароль має містити щонайменше 8 символів");

        RuleFor(x => x.FullName)
            .MaximumLength(PersonName.MaxLength).WithMessage("Ім'я задовге")
            .Must(PersonName.IsSafe).WithMessage(PersonName.FormatMessage);

        RuleFor(x => x.Phone)
            .Must(PhoneNumber.IsValid).WithMessage(PhoneNumber.FormatMessage)
            .When(x => !string.IsNullOrWhiteSpace(x.Phone));
    }
}
