using VypusknykPlus.Application.DTOs;
using VypusknykPlus.Application.DTOs.Products;

namespace VypusknykPlus.Application.Services;

public interface IProductService
{
    Task<PagedResponse<ProductResponse>> GetAllAsync(ProductQueryParams query);
    Task<ProductResponse?> GetByIdAsync(long id);
    Task<List<ProductFacet>> GetFacetsAsync(string? search = null);
    /// <summary>Up to four products like this one</summary>
    Task<List<ProductResponse>> GetRelatedAsync(long id);
}
