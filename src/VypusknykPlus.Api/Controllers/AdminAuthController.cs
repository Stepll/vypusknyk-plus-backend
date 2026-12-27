using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Controllers;

[ApiController]
[Route("api/v1/admin/auth")]
public class AdminAuthController : ControllerBase
{
    private readonly IAdminAuthService _auth;

    public AdminAuthController(IAdminAuthService auth) => _auth = auth;

    [HttpPost("login")]
    [EnableRateLimiting(RateLimits.Login)]
    public async Task<ActionResult<AdminAuthResponse>> Login([FromBody] AdminLoginRequest request)
    {
        var response = await _auth.LoginAsync(request,
            new AdminClient(HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString(), Request.Headers.UserAgent.ToString()));
        return Ok(response);
    }

    private long CurrentAdminId => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("two-factor"), Authorize(Roles = "Admin"), AnyAdmin]
    public async Task<ActionResult<AdminTwoFactorStatus>> TwoFactor() => Ok(await _auth.GetTwoFactorAsync(CurrentAdminId));

    [HttpPost("two-factor/setup"), Authorize(Roles = "Admin"), AnyAdmin]
    public async Task<ActionResult<AdminTwoFactorSetup>> Setup([FromBody] AdminTwoFactorRequest request) =>
        Ok(await _auth.SetupTwoFactorAsync(CurrentAdminId, request.Password));

    [HttpPost("two-factor/enable"), Authorize(Roles = "Admin"), AnyAdmin]
    public async Task<ActionResult<AdminRecoveryCodes>> Enable([FromBody] AdminTwoFactorRequest request) =>
        Ok(await _auth.EnableTwoFactorAsync(CurrentAdminId, request.Code));

    [HttpPost("two-factor/disable"), Authorize(Roles = "Admin"), AnyAdmin]
    public async Task<IActionResult> Disable([FromBody] AdminTwoFactorRequest request)
    {
        await _auth.DisableTwoFactorAsync(CurrentAdminId, request.Password, request.Code);
        return NoContent();
    }
}
