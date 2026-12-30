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
    private readonly IAdminProfileService _profile;
    private readonly IAdminMcpTokenService _tokens;

    public AdminAdminsController(IAdminService admin, IAdminAccessService access, IAdminAuthService auth,
        IAdminProfileService profile, IAdminMcpTokenService tokens)
    {
        _profile = profile;
        _tokens = tokens;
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
        var admins = await _admin.GetAdminsAsync(page, pageSize);
        // Who signs in without the second factor is a hint for an attacker
        if (!await IsSuperAdminAsync()) foreach (var a in admins.Items) a.TwoFactorEnabled = null;
        return Ok(admins);
    }

    [HttpGet("{id:long}")]
    [AdminPage("admins", ReadAlso = ["history"], AllowSelf = true)]
    public async Task<ActionResult<AdminAdminDetailResponse>> GetById(long id)
    {
        var admin = await _admin.GetAdminDetailAsync(id);
        return admin is null ? NotFound() : Ok(admin);
    }

    [HttpGet("{id:long}/security")]
    [AdminPage("admins", AllowSelf = true)]
    public async Task<ActionResult<AdminSecurityInfo>> GetSecurity(long id) =>
        id == CurrentAdminId || await IsSuperAdminAsync() ? Ok(await _profile.GetSecurityAsync(id)) : Forbid();

    // The same data as the change history, so the same right; everybody may see their own
    [HttpGet("{id:long}/logs")]
    [AdminPage("history", AllowSelf = true)]
    public async Task<ActionResult<PagedResponse<AuditLogResponse>>> GetLogs(
        long id, [FromQuery] string kind = "actions", [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
        Ok(await _profile.GetLogsAsync(id, kind, page, pageSize));

    [HttpPatch("{id:long}/info")]
    [AdminPage("admins", AllowSelf = true)]
    public async Task<ActionResult<AdminAdminDetailResponse>> ChangeInfo(long id, [FromBody] PatchAdminInfoRequest request)
    {
        await _profile.ChangeInfoAsync(CurrentAdminId, id, request);
        return Ok(await _admin.GetAdminDetailAsync(id));
    }

    [HttpDelete("{id:long}/assistant-tokens/{tokenId:long}")]
    [AdminPage("admins", AllowSelf = true)]
    public async Task<IActionResult> RevokeToken(long id, long tokenId)
    {
        if (id != CurrentAdminId && !await IsSuperAdminAsync()) return Forbid();
        await _tokens.RevokeAsync(id, tokenId, CurrentAdminId);
        return NoContent();
    }

    private async Task<bool> IsSuperAdminAsync() => (await _access.GetAsync(CurrentAdminId))?.IsSuperAdmin ?? false;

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
