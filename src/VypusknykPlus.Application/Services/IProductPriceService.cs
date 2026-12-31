using VypusknykPlus.Application.DTOs.Admin;

namespace VypusknykPlus.Application.Services;

public interface IProductPriceService
{
    /// <summary>All products except the removed ones</summary>
    Task<List<ProductPriceResponse>> GetAsync();
    Task<ProductPricesSaved> SaveAsync(IReadOnlyCollection<ProductPriceChange> items);
    /// <summary>The latest changes of several prices at once, the newest first</summary>
    Task<List<ProductPricesBatch>> GetBatchesAsync();
}
