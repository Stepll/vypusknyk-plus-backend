using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Api.Infrastructure;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("settings.info-pages")]
[Route("api/v1/admin/page-content")]
public class AdminPageContentController(IPageContentService pageContent) : ControllerBase
{
    [HttpGet("{slug}")]
    public async Task<IActionResult> Get(string slug)
    {
        var data = await pageContent.GetDataAsync(slug);
        if (data is null) return NotFound();
        return Content(data, "application/json");
    }

    [HttpPut("{slug}")]
    public async Task<IActionResult> Update(string slug, [FromBody] object body)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(body);
        var data = await pageContent.UpsertDataAsync(slug, json);
        return Content(data, "application/json");
    }

    [HttpPost("{slug}/images")]
    [RequestSizeLimit(5 * 1024 * 1024)]
    public async Task<ActionResult<UploadImageResponse>> UploadImage(string slug, [FromQuery] string field, IFormFile file)
    {
        if (file is null || file.Length == 0) return BadRequest("No file");
        await using var stream = file.OpenReadStream();
        var type = await ImageFile.DetectAsync(stream);
        if (type is null)
            return BadRequest(new { message = "Файл не є зображенням JPG, PNG або WebP" });

        var url = await pageContent.UploadImageAsync(slug, field, stream, type);
        return Ok(new UploadImageResponse(url));
    }
}

public record UploadImageResponse(string Url);
