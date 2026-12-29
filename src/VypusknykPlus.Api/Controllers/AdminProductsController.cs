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

    public AdminProductsController(IAdminService admin) => _admin = admin;

    [HttpGet]
    public async Task<ActionResult<PagedResponse<AdminProductResponse>>> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        return Ok(await _admin.GetProductsAsync(page, pageSize));
    }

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

    [HttpPost("{id:long}/images")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<AdminProductDetailResponse>> UploadImage(long id, IFormFile image)
    {
        if (image is null || image.Length == 0)
            return BadRequest(new { message = "No image file provided." });

        await using var stream = image.OpenReadStream();
        var type = await ImageFile.DetectAsync(stream);
        if (type is null)
            return BadRequest(new { message = "Файл не є зображенням JPG, PNG або WebP" });

        var result = await _admin.UploadProductImageAsync(id, stream, type);
        return Ok(result);
    }

    [HttpDelete("{id:long}/images/{imageId:long}")]
    public async Task<ActionResult<AdminProductDetailResponse>> DeleteImage(long id, long imageId)
    {
        var result = await _admin.DeleteProductImageAsync(id, imageId);
        return Ok(result);
    }

    [HttpPatch("{id:long}/images/{imageId:long}/preview")]
    public async Task<ActionResult<AdminProductDetailResponse>> SetPreview(long id, long imageId)
    {
        var result = await _admin.SetPreviewImageAsync(id, imageId);
        return Ok(result);
    }
}
