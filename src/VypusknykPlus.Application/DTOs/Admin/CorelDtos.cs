using FluentValidation;

namespace VypusknykPlus.Application.DTOs.Admin;

public record CorelFileResponse(long Id, string Name, long Size, int Templates, DateTime UpdatedAt);

/// <summary>Templates whose objects are no longer in the new file: they must be chosen again</summary>
public record CorelFileReplacedResponse(CorelFileResponse File, List<string> Broken);

/// <summary>A text inside an object. Only flat texts can be changed from order to order</summary>
public record CorelTextResponse(long Id, string Text, bool CanChange);

/// <summary>Where the object lies on the picture of the page, in millimetres from its left top corner</summary>
public record CorelObjectResponse(long Id, double X, double Y, double Width, double Height, List<CorelTextResponse>? Texts);

public record CorelPageResponse(long Id, string Name, double Width, double Height, List<CorelObjectResponse> Objects, DateTime UpdatedAt);

/// <summary>Named is for orders with names, otherwise the product uses the template for orders without them</summary>
public record CorelTemplateProduct(long Id, string Name, bool Named);

public record CorelTemplateResponse(
    long Id, string Name, long FileId, string FileName, long[] ObjectIds, long? NameObjectId, long? ClassObjectId, long? SchoolObjectId,
    List<CorelTemplateProduct> Products, DateTime UpdatedAt);

public class SaveCorelTemplateRequest
{
    public string Name { get; set; } = string.Empty;
    public long FileId { get; set; }
    public List<long> ObjectIds { get; set; } = [];
    public long? NameObjectId { get; set; }
    public long? ClassObjectId { get; set; }
    public long? SchoolObjectId { get; set; }
    /// <summary>Products that are printed from it. null leaves them as they are</summary>
    public List<long>? ProductIds { get; set; }
}

public class SaveCorelTemplateRequestValidator : AbstractValidator<SaveCorelTemplateRequest>
{
    public SaveCorelTemplateRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Вкажіть назву шаблону").MaximumLength(200);
        RuleFor(x => x.ObjectIds).NotEmpty().WithMessage("Обведіть стрічку на аркуші")
            .Must(ids => ids.Count <= 20_000).WithMessage("Забагато об'єктів. Обведіть лише одну стрічку");
        RuleFor(x => x).Must(x => new[] { x.NameObjectId, x.ClassObjectId, x.SchoolObjectId }.OfType<long>().GroupBy(i => i).All(g => g.Count() == 1))
            .WithMessage("Один напис не може бути водночас іменем, класом або школою");
    }
}

public class ProductCorelRequest
{
    public long? TemplateId { get; set; }
    public long? NamedTemplateId { get; set; }
}
