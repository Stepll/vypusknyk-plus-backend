using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Controllers;

/// <summary>Templates of ribbons in CorelDRAW files. The sheets for printing are given out by the controllers of orders and designs</summary>
[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("products")]
[Route("api/v1/admin/corel")]
public class AdminCorelController(ICorelService corel) : ControllerBase
{
    private const int UploadSize = CorelService.MaxFileSize + 64 * 1024; // the form around the file

    [HttpGet("files")]
    public async Task<ActionResult<List<CorelFileResponse>>> GetFiles() => Ok(await corel.GetFilesAsync());

    [HttpPost("files"), Consumes("multipart/form-data"), RequestSizeLimit(UploadSize)]
    public async Task<ActionResult<CorelFileResponse>> AddFile(IFormFile file) => Ok(await corel.AddFileAsync(file.FileName, await ReadAsync(file)));

    /// <summary>A new version of the file, its templates find their objects by number</summary>
    [HttpPut("files/{id:long}"), Consumes("multipart/form-data"), RequestSizeLimit(UploadSize)]
    public async Task<ActionResult<CorelFileReplacedResponse>> ReplaceFile(long id, IFormFile file) => Ok(await corel.ReplaceFileAsync(id, file.FileName, await ReadAsync(file)));

    [HttpDelete("files/{id:long}")]
    public async Task<IActionResult> DeleteFile(long id)
    {
        await corel.DeleteFileAsync(id);
        return NoContent();
    }

    /// <summary>The objects of the page, to choose a template among them</summary>
    [HttpGet("files/{id:long}")]
    public async Task<ActionResult<CorelPageResponse>> GetPage(long id) => Ok(await corel.GetPageAsync(id));

    [HttpGet("files/{id:long}/picture")]
    public async Task<FileContentResult> GetFilePicture(long id) => Picture(await corel.GetFilePictureAsync(id));

    [HttpGet("templates")]
    public async Task<ActionResult<List<CorelTemplateResponse>>> GetTemplates() => Ok(await corel.GetTemplatesAsync());

    [HttpPost("templates")]
    public async Task<ActionResult<CorelTemplateResponse>> AddTemplate([FromBody] SaveCorelTemplateRequest request) => Ok(await corel.SaveTemplateAsync(null, request));

    [HttpPut("templates/{id:long}")]
    public async Task<ActionResult<CorelTemplateResponse>> SaveTemplate(long id, [FromBody] SaveCorelTemplateRequest request) => Ok(await corel.SaveTemplateAsync(id, request));

    [HttpDelete("templates/{id:long}")]
    public async Task<IActionResult> DeleteTemplate(long id)
    {
        await corel.DeleteTemplateAsync(id);
        return NoContent();
    }

    [HttpGet("templates/{id:long}/picture")]
    public async Task<FileContentResult> GetTemplatePicture(long id) => Picture(await corel.GetTemplatePictureAsync(id));

    [HttpGet("templates/{id:long}/example")]
    public async Task<CorelFileResult> GetExample(long id) => new(await corel.GetExampleAsync(id));

    /// <summary>Which templates a product is printed from</summary>
    [HttpPut("products/{id:long}")]
    public async Task<IActionResult> SetProduct(long id, [FromBody] ProductCorelRequest request)
    {
        await corel.SetProductAsync(id, request);
        return NoContent();
    }

    private FileContentResult Picture(byte[] packed)
    {
        // The address changes with every new version of the picture
        Response.Headers.CacheControl = "private, max-age=604800";
        Response.Headers.ContentEncoding = "gzip";
        return File(packed, "image/svg+xml");
    }

    private static async Task<byte[]> ReadAsync(IFormFile file)
    {
        using var content = new MemoryStream();
        await file.CopyToAsync(content);
        return content.ToArray();
    }
}
