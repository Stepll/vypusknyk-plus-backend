using FluentValidation;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Application.DTOs.Auth;

public class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator()
    {
        RuleFor(x => x.FullName)
            .NotEmpty().WithMessage("Ім'я обов'язкове")
            .MaximumLength(PersonName.MaxLength).WithMessage("Ім'я задовге")
            .Must(PersonName.IsSafe).WithMessage(PersonName.FormatMessage);

        RuleFor(x => x.Phone)
            .Must(PhoneNumber.IsValid).WithMessage(PhoneNumber.FormatMessage)
            .When(x => !string.IsNullOrWhiteSpace(x.Phone));
    }
}
