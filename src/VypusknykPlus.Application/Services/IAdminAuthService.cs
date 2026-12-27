using VypusknykPlus.Application.DTOs.Admin;

namespace VypusknykPlus.Application.Services;

/// <summary>Where a sign-in comes from, for the history and the letter about a new device.</summary>
public record AdminClient(string? Ip, string? Browser);

public interface IAdminAuthService
{
    Task<AdminAuthResponse> LoginAsync(AdminLoginRequest request, AdminClient client);
    /// <summary>Throws ArgumentException when the password is wrong: a 401 would sign the admin out.</summary>
    Task CheckPasswordAsync(long adminId, string? password);

    Task<AdminTwoFactorStatus> GetTwoFactorAsync(long adminId);
    Task<AdminTwoFactorSetup> SetupTwoFactorAsync(long adminId, string? password);
    Task<AdminRecoveryCodes> EnableTwoFactorAsync(long adminId, string? code);
    Task DisableTwoFactorAsync(long adminId, string? password, string? code);
    /// <summary>For an admin who lost the phone; done by a super admin.</summary>
    Task ResetTwoFactorAsync(long actorId, long adminId);
}
