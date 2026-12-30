using FluentValidation;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.DTOs.Admin;

public class ProductPreviewRequest
{
    /// <summary>true is a card for the whole row of the catalog, false is a usual tile</summary>
    public bool? Wide { get; set; }

    /// <summary>null shows the photo without a chosen part</summary>
    public PreviewCrop? Crop { get; set; }
}

public class ProductPreviewRequestValidator : AbstractValidator<ProductPreviewRequest>
{
    public ProductPreviewRequestValidator()
    {
        RuleFor(x => x.Wide).NotNull().WithMessage("Вкажіть форму превʼю");
        RuleFor(x => x.Crop).Must(crop => crop is null || crop.IsInsidePhoto()).WithMessage("Вибрана зона виходить за межі фото");
    }
}
