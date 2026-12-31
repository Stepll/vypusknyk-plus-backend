using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Application.DTOs;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Api.Infrastructure;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("products")]
[Route("api/v1/admin/products")]
public class AdminProductsController : ControllerBase
{
    private readonly IAdminService _admin;
    private readonly IProductSheetService _sheets;
    private readonly IRemoteImages _remoteImages;
    private readonly IProductPriceService _prices;

    public AdminProductsController(IAdminService admin, IProductSheetService sheets, IRemoteImages remoteImages, IProductPriceService prices) =>
        (_admin, _sheets, _remoteImages, _prices) = (admin, sheets, remoteImages, prices);

    [HttpGet]
    public async Task<ActionResult<PagedResponse<AdminProductResponse>>> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] bool? hidden = null,
        [FromQuery] string? search = null,
        [FromQuery] bool withRemoved = false)
    {
        return Ok(await _admin.GetProductsAsync(page, pageSize, hidden, search, withRemoved));
    }

    /// <summary>The products before and after this one in the list with the same filter</summary>
    [HttpGet("{id:long}/neighbors")]
    public async Task<ActionResult<ProductNeighborsResponse>> GetNeighbors(long id, [FromQuery] bool? hidden = null, [FromQuery] string? search = null, [FromQuery] bool withRemoved = false) =>
        Ok(await _admin.GetProductNeighborsAsync(id, hidden, search, withRemoved));

    [HttpGet("{id:long}")]
    public async Task<ActionResult<AdminProductDetailResponse>> GetById(long id)
    {
        var product = await _admin.GetProductAsync(id);
        if (product is null) return NotFound();
        return Ok(product);
    }

    /// <summary>Characteristics to offer for each category while filling in a product</summary>
    [HttpGet("attribute-sets")]
    public async Task<ActionResult<List<ProductAttributeSetResponse>>> GetAttributeSets() =>
        Ok(await _admin.GetProductAttributeSetsAsync());

    /// <summary>An Excel file with all products, or only with the headers</summary>
    [HttpGet("excel")]
    public async Task<FileContentResult> GetExcel([FromQuery] bool empty = false) =>
        File(await _sheets.ExportAsync(!empty), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");

    /// <summary>What the table would change. With save=true it also saves the rows without errors</summary>
    [HttpPost("import")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<ProductImportResponse>> Import([FromBody] ProductImportRequest request, [FromQuery] bool save = false) =>
        Ok(await _sheets.ImportAsync(request, save));

    [HttpPost]
    public async Task<ActionResult<AdminProductDetailResponse>> Create([FromBody] SaveProductRequest request)
    {
        var product = await _admin.CreateProductAsync(request);
        return CreatedAtAction(nameof(GetById), new { id = product.Id }, product);
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<AdminProductDetailResponse>> Update(long id, [FromBody] SaveProductRequest request)
    {
        var product = await _admin.UpdateProductAsync(id, request);
        return Ok(product);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        await _admin.DeleteProductAsync(id);
        return NoContent();
    }

    /// <summary>Shows, hides or removes many products at once</summary>
    [HttpPatch("status")]
    public async Task<ActionResult<ProductStatusResponse>> SetStatus([FromBody] ProductStatusRequest request) =>
        Ok(new ProductStatusResponse(await _admin.SetProductsStatusAsync(request.Ids, request.IsDeleted!.Value, request.IsRemoved)));

    /// <summary>All products at once, with what the page of prices chooses them by</summary>
    [HttpGet("prices")]
    public async Task<ActionResult<List<ProductPriceResponse>>> GetPrices() => Ok(await _prices.GetAsync());

    [HttpPatch("prices")]
    public async Task<ActionResult<ProductPricesSaved>> SavePrices([FromBody] ProductPricesRequest request) => Ok(await _prices.SaveAsync(request.Items));

    /// <summary>Which prices were changed together lately, to return the old ones</summary>
    [HttpGet("prices/changes")]
    public async Task<ActionResult<List<ProductPricesBatch>>> GetPriceChanges() => Ok(await _prices.GetBatchesAsync());

    [HttpPost("{id:long}/images")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<AdminProductDetailResponse>> UploadImage(long id, IFormFile image, [FromForm] string? source = null)
    {
        if (image is null || image.Length == 0)
            return BadRequest(new { message = "No image file provided." });

        await using var stream = image.OpenReadStream();
        var type = await ImageFile.DetectAsync(stream);
        if (type is null)
            return BadRequest(new { message = "Файл не є зображенням JPG, PNG або WebP" });

        var result = await _admin.UploadProductImageAsync(id, stream, type, source);
        return Ok(result);
    }

    [HttpPost("{id:long}/images/by-link")]
    public async Task<ActionResult<AdminProductDetailResponse>> AddImageByLink(long id, [FromBody] ProductImageLinkRequest request)
    {
        var (content, type) = await _remoteImages.DownloadAsync(request.Url, HttpContext.RequestAborted);
        await using (content)
            return Ok(await _admin.UploadProductImageAsync(id, content, type, request.Url!.Trim()));
    }

    [HttpDelete("{id:long}/images/{imageId:long}")]
    public async Task<ActionResult<AdminProductDetailResponse>> DeleteImage(long id, long imageId)
    {
        var result = await _admin.DeleteProductImageAsync(id, imageId);
        return Ok(result);
    }

    /// <summary>The shape of the card in the catalog and the part of the main photo on it</summary>
    [HttpPut("{id:long}/preview")]
    public async Task<ActionResult<AdminProductDetailResponse>> SetCatalogPreview(long id, [FromBody] ProductPreviewRequest request) =>
        Ok(await _admin.SetProductPreviewAsync(id, request));

    /// <summary>Makes the product and the listed ones variants of each other</summary>
    [HttpPut("{id:long}/variants")]
    public async Task<ActionResult<AdminProductDetailResponse>> SetVariants(long id, [FromBody] ProductVariantsRequest request) =>
        Ok(await _admin.SetProductVariantsAsync(id, request));

    [HttpPatch("{id:long}/images/{imageId:long}/preview")]
    public async Task<ActionResult<AdminProductDetailResponse>> SetPreview(long id, long imageId)
    {
        var result = await _admin.SetPreviewImageAsync(id, imageId);
        return Ok(result);
    }
}
