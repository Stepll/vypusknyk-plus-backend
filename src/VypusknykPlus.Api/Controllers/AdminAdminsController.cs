using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VypusknykPlus.Application.DTOs;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Services;
using System.Security.Claims;
using VypusknykPlus.Api.Infrastructure;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin")]
[AdminPage("admins", ReadAlso = ["history"])]
[Route("api/v1/admin/admins")]
public class AdminAdminsController : ControllerBase
{
    private readonly IAdminService _admin;
    private readonly IAdminAccessService _access;
    private readonly IAdminAuthService _auth;

    public AdminAdminsController(IAdminService admin, IAdminAccessService access, IAdminAuthService auth)
    {
        _auth = auth;
        _admin = admin;
        _access = access;
    }

    private long CurrentAdminId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<ActionResult<PagedResponse<AdminAdminResponse>>> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        return Ok(await _admin.GetAdminsAsync(page, pageSize));
    }

    [HttpGet("{id:long}")]
    [AdminPage("admins", ReadAlso = ["history"], AllowSelf = true)]
    public async Task<ActionResult<AdminAdminDetailResponse>> GetById(long id)
    {
        var admin = await _admin.GetAdminDetailAsync(id);
        return admin is null ? NotFound() : Ok(admin);
    }

    [HttpPost]
    public async Task<ActionResult<AdminAdminDetailResponse>> Create([FromBody] CreateAdminRequest request)
    {
        await _access.EnsureCanAssignRoleAsync(CurrentAdminId, request.RoleId);
        var admin = await _admin.CreateAdminAsync(request);
        return Created(string.Empty, admin);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        await _access.EnsureCanDeleteAdminAsync(CurrentAdminId, id);
        await _admin.DeleteAdminAsync(id);
        return NoContent();
    }

    [HttpPatch("{id:long}/password")]
    [AdminPage("admins", AllowSelf = true)]
    public async Task<IActionResult> ChangePassword(long id, [FromBody] ChangeAdminPasswordRequest request)
    {
        await _access.EnsureCanChangePasswordAsync(CurrentAdminId, id);
        if (id == CurrentAdminId) await _auth.CheckPasswordAsync(id, request.CurrentPassword);
        await _admin.ChangeAdminPasswordAsync(id, request.NewPassword);
        return NoContent();
    }

    [HttpDelete("{id:long}/two-factor")]
    public async Task<IActionResult> ResetTwoFactor(long id)
    {
        await _access.EnsureCanChangeRoleOfAdminAsync(CurrentAdminId);
        await _auth.ResetTwoFactorAsync(CurrentAdminId, id);
        return NoContent();
    }

    [HttpPatch("{id:long}/role")]
    public async Task<ActionResult<AdminAdminDetailResponse>> ChangeRole(long id, [FromBody] ChangeAdminRoleRequest request)
    {
        await _access.EnsureCanChangeRoleOfAdminAsync(CurrentAdminId);
        var admin = await _admin.ChangeAdminRoleAsync(id, request.RoleId);
        return Ok(admin);
    }
}
