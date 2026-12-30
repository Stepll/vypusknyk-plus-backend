using FluentValidation;

namespace VypusknykPlus.Application.DTOs.Admin;

public class ProductStatusRequest
{
    public List<long> Ids { get; set; } = [];

    /// <summary>true hides the products from the shop, false shows them</summary>
    public bool? IsDeleted { get; set; }
    /// <summary>Counts only with IsDeleted</summary>
    public bool IsRemoved { get; set; }
}

/// <param name="Changed">Products that already had this status are not counted</param>
public record ProductStatusResponse(int Changed);

public class ProductStatusRequestValidator : AbstractValidator<ProductStatusRequest>
{
    public ProductStatusRequestValidator()
    {
        RuleFor(x => x.Ids).NotEmpty().WithMessage("Виберіть товари")
            .Must(ids => ids is null || ids.Count <= 5000).WithMessage("За один раз можна змінити до 5000 товарів");
        RuleFor(x => x.IsDeleted).NotNull().WithMessage("Вкажіть статус");
    }
}
