using FluentValidation;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.DTOs.Admin;

/// <summary>A product with everything its price may depend on</summary>
public record ProductPriceResponse
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string? Sku { get; init; }
    public decimal Price { get; init; }
    public string? ImageUrl { get; init; }
    public long CategoryId { get; init; }
    public string CategoryName { get; init; } = "";
    public long? SubcategoryId { get; init; }
    public string? SubcategoryName { get; init; }
    public string Availability { get; init; } = "";
    public bool Popular { get; init; }
    public bool IsNew { get; init; }
    public bool IsDeleted { get; init; }
    public string? VariantGroup { get; init; }
    public List<ProductAttribute> Attributes { get; init; } = [];
    /// <summary>What such a ribbon costs with a name. A ribbon with exactly this price also has the price for many. null if names are not printed on the product</summary>
    public decimal? NamedPrice { get; init; }
}

/// <param name="Was">The price the admin saw. If it is another one by now, the product is skipped</param>
public record ProductPriceChange(long Id, decimal Was, decimal Price);

public class ProductPricesRequest
{
    public List<ProductPriceChange> Items { get; set; } = [];
}

/// <param name="Skipped">Products that are gone or got another price in the meantime</param>
public record ProductPricesSaved(int Changed, List<long> Skipped);

/// <summary>Prices that were changed together</summary>
public record ProductPricesBatch(DateTime At, string AdminName, List<ProductPriceChange> Items);

public class ProductPricesRequestValidator : AbstractValidator<ProductPricesRequest>
{
    public ProductPricesRequestValidator()
    {
        RuleFor(x => x.Items).NotEmpty().WithMessage("Немає нових цін")
            .Must(items => items is null || items.Count <= 5000).WithMessage("За один раз можна змінити до 5000 цін")
            .Must(items => items is null || items.DistinctBy(i => i.Id).Count() == items.Count).WithMessage("Один товар указано двічі");
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.Price).GreaterThan(0).WithMessage(i => $"Товар {i.Id}: ціна має бути більша за 0")
                .LessThan(1_000_000).WithMessage(i => $"Товар {i.Id}: ціна завелика")
                .Must(price => decimal.Round(price, 2) == price).WithMessage(i => $"Товар {i.Id}: у ціні може бути до двох знаків після коми");
        });
    }
}
