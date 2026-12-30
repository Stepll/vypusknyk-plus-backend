using VypusknykPlus.Application.DTOs;
using VypusknykPlus.Application.DTOs.Admin;

namespace VypusknykPlus.Application.Services;

public interface IAdminService
{
    Task<PagedResponse<AdminOrderResponse>> GetOrdersAsync(int page, int pageSize, string? status, bool awaitingPayment = false, string? source = null);
    Task<List<OrderBoardColumn>> GetOrderBoardAsync();
    Task<AdminOrderResponse?> GetOrderAsync(long id);
    Task UpdateOrderStatusAsync(long id, string status, string? adminName = null);
    Task SetTrackingNumberAsync(long id, string? number, string? adminName = null);

    Task<PagedResponse<AdminProductResponse>> GetProductsAsync(int page, int pageSize, bool? hidden = null, string? search = null, bool withRemoved = false);
    Task<ProductNeighborsResponse> GetProductNeighborsAsync(long id, bool? hidden = null, string? search = null, bool withRemoved = false);
    Task<AdminProductDetailResponse?> GetProductAsync(long id);
    Task<List<ProductAttributeSetResponse>> GetProductAttributeSetsAsync();
    Task<AdminProductDetailResponse> CreateProductAsync(SaveProductRequest request);
    Task<AdminProductDetailResponse> UpdateProductAsync(long id, SaveProductRequest request);
    Task DeleteProductAsync(long id);
    Task<int> SetProductsStatusAsync(List<long> ids, bool hidden, bool removed = false);
    Task<AdminProductDetailResponse> UploadProductImageAsync(long productId, Stream stream, string contentType, string? source = null);
    Task<AdminProductDetailResponse> DeleteProductImageAsync(long productId, long imageId);
    Task<AdminProductDetailResponse> SetPreviewImageAsync(long productId, long imageId);
    Task<AdminProductDetailResponse> SetProductPreviewAsync(long productId, ProductPreviewRequest request);
    Task<AdminProductDetailResponse> SetProductVariantsAsync(long productId, ProductVariantsRequest request);

    Task<PagedResponse<AdminUserResponse>> GetUsersAsync(int page, int pageSize);
    Task<AdminUserDetailResponse?> GetUserAsync(long id);
    Task<AdminUserDetailResponse?> PatchUserInfoAsync(long id, PatchUserInfoRequest request);
    Task<AdminUserDetailResponse?> PatchUserVerificationAsync(long id, PatchUserVerificationRequest request);
    Task SendUserActivationEmailAsync(long id);
    Task SendUserEmailAsync(long id, string subject, string body);

    Task<PagedResponse<AdminSavedDesignResponse>> GetSavedDesignsAsync(int page, int pageSize);
    Task<AdminSavedDesignDetailResponse?> GetSavedDesignAsync(long id);
    Task DeleteSavedDesignAsync(long id);
    Task<PagedResponse<AdminAdminResponse>> GetAdminsAsync(int page, int pageSize);
    Task<AdminAdminDetailResponse?> GetAdminDetailAsync(long id);
    Task<AdminAdminDetailResponse> CreateAdminAsync(CreateAdminRequest request);
    Task DeleteAdminAsync(long id);
    Task ChangeAdminPasswordAsync(long id, string newPassword);
    Task<AdminAdminDetailResponse> ChangeAdminRoleAsync(long id, long? roleId);
}
