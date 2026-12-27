using FluentValidation;

namespace VypusknykPlus.Application.DTOs.Admin;

public static class AdminPasswordRule
{
    // BCrypt reads only the first 72 bytes
    public static IRuleBuilderOptions<T, string> AdminPassword<T>(this IRuleBuilder<T, string> rule) => rule
        .MinimumLength(12).WithMessage("Пароль адміна має містити щонайменше 12 символів")
        .Must(p => System.Text.Encoding.UTF8.GetByteCount(p ?? "") <= 72).WithMessage("Пароль задовгий");
}

public class CreateAdminRequestValidator : AbstractValidator<CreateAdminRequest>
{
    public CreateAdminRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().WithMessage("Вкажіть email").EmailAddress().WithMessage("Невірний формат email");
        RuleFor(x => x.FullName).NotEmpty().WithMessage("Вкажіть ім'я");
        RuleFor(x => x.Password).AdminPassword();
    }
}

public class ChangeAdminPasswordRequestValidator : AbstractValidator<ChangeAdminPasswordRequest>
{
    public ChangeAdminPasswordRequestValidator() => RuleFor(x => x.NewPassword).AdminPassword();
}
