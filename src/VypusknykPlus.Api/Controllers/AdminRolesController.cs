using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Services;
using System.Security.Claims;
using VypusknykPlus.Api.Infrastructure;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("settings.roles", ReadAlso = ["admins"])]
[Route("api/v1/admin/roles")]
public class AdminRolesController : ControllerBase
{
    private readonly IAdminRoleService _roles;
    private readonly IAdminAccessService _access;

    public AdminRolesController(IAdminRoleService roles, IAdminAccessService access)
    {
        _roles = roles;
        _access = access;
    }

    private long CurrentAdminId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<List<RoleResponse>>> GetAll()
        => Ok(await _roles.GetRolesAsync());

    [HttpGet("{id:long}")]
    public async Task<ActionResult<RoleResponse>> GetById(long id)
    {
        var role = await _roles.GetRoleAsync(id);
        return role is null ? NotFound() : Ok(role);
    }

    [HttpPost]
    public async Task<ActionResult<RoleResponse>> Create([FromBody] CreateRoleRequest request)
    {
        await _access.EnsureCanSaveRoleAsync(CurrentAdminId, null, request.Pages);
        var role = await _roles.CreateRoleAsync(request);
        return Created(string.Empty, role);
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<RoleResponse>> Update(long id, [FromBody] UpdateRoleRequest request)
    {
        await _access.EnsureCanSaveRoleAsync(CurrentAdminId, id, request.Pages);
        var role = await _roles.UpdateRoleAsync(id, request);
        return Ok(role);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        await _access.EnsureCanSaveRoleAsync(CurrentAdminId, id, []);
        await _roles.DeleteRoleAsync(id);
        return NoContent();
    }
}
