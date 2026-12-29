namespace VypusknykPlus.Application.DTOs.Products;

/// <summary>How many products share these properties. The shop builds its filters from them, without empty ones</summary>
public record ProductFacet(long CategoryId, long? SubcategoryId, string? Color, bool IsNew, int Count);
