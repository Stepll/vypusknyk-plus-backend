using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Controllers;

/// <summary>Personal links with which an admin connects Claude or ChatGPT to the panel. Everybody manages only their own.</summary>
[ApiController]
[Authorize(Roles = "Admin"), AnyAdmin]
[Route("api/v1/admin/auth/mcp-tokens")]
public class AdminMcpTokensController(IAdminMcpTokenService tokens) : ControllerBase
{
    private long CurrentAdminId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<List<AdminMcpTokenInfo>>> GetAll() => Ok(await tokens.ListAsync(CurrentAdminId));

    [HttpPost]
    public async Task<ActionResult<AdminMcpTokenCreated>> Create([FromBody] CreateAdminMcpTokenRequest request) =>
        Ok(await tokens.CreateAsync(CurrentAdminId, request));

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Revoke(long id)
    {
        await tokens.RevokeAsync(CurrentAdminId, id);
        return NoContent();
    }
}
