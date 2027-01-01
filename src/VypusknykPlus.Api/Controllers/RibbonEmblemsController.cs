using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Route("api/v1/ribbon-emblems")]
public class RibbonEmblemsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IImageService _imageService;

    public RibbonEmblemsController(AppDbContext db, IImageService imageService)
    {
        _db = db;
        _imageService = imageService;
    }

    /// <param name="withHidden">For ribbons made earlier: their emblem may be hidden or deleted since then</param>
    [HttpGet]
    public async Task<IActionResult> GetActive([FromQuery] bool withHidden = false)
    {
        var all = withHidden ? _db.RibbonEmblems.IgnoreQueryFilters() : _db.RibbonEmblems.Where(e => e.IsActive);
        var rows = await all
            .OrderBy(e => e.Position).ThenBy(e => e.Id)
            .ToListAsync();
        return Ok(rows.Select(e => new RibbonEmblemResponse
        {
            Id          = e.Id,
            Name        = e.Name,
            Slug        = e.Slug,
            SvgUrlLeft  = _imageService.GetPublicUrl(e.SvgKeyLeft),
            SvgUrlRight = _imageService.GetPublicUrl(e.SvgKeyRight),
            IsActive    = e.IsActive,
            SortOrder   = e.SortOrder,
            Position    = e.Position,
        }));
    }
}
