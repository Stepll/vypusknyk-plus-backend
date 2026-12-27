namespace VypusknykPlus.Application.DTOs.Admin;

public class AdminAuthResponse
{
    public long Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public bool IsSuperAdmin { get; set; }
    public string Token { get; set; } = string.Empty;

    /// <summary>The password is right, but the code is needed: there is no token yet.</summary>
    public bool TwoFactorRequired { get; set; }
    public bool TwoFactorEnabled { get; set; }
    public RoleInfo? Role { get; set; }
}
