using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Application.DTOs;
using VypusknykPlus.Application.DTOs.Products;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.DTOs.AppSettings;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Route("api/v1/[controller]")]
public class ProductsController(IProductService productService, IAppSettingsService appSettings) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResponse<ProductResponse>>> GetAll(
        [FromQuery] ProductQueryParams query)
    {
        var settings = await appSettings.GetPublicAsync();
        if (settings.TryGetValue("catalog_enabled", out var v) && v == "false")
            return StatusCode(503, new { message = "Каталог тимчасово недоступний." });

        var response = await productService.GetAllAsync(query);
        return Ok(response);
    }

    [HttpGet("facets")]
    public async Task<ActionResult<List<ProductFacet>>> GetFacets([FromQuery] string? search) => Ok(await productService.GetFacetsAsync(search));

    [HttpGet("{id:long}/related")]
    public async Task<ActionResult<List<ProductResponse>>> GetRelated(long id) => Ok(await productService.GetRelatedAsync(id));

    [HttpGet("{id:long}")]
    public async Task<ActionResult<ProductResponse>> GetById(long id)
    {
        var response = await productService.GetByIdAsync(id);
        if (response is null) return NotFound();
        return Ok(response);
    }
}
