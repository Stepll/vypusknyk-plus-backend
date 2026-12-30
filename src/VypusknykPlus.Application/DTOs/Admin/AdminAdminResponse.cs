namespace VypusknykPlus.Application.DTOs.Admin;

public class AdminAdminResponse
{
    public long Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public bool IsDeleted { get; set; }
    /// <summary>Null for those who may not know it: only a super admin sees it.</summary>
    public bool? TwoFactorEnabled { get; set; }
    public RoleInfo? Role { get; set; }
}
