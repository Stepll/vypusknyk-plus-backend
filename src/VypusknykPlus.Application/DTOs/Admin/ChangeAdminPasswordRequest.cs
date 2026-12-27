namespace VypusknykPlus.Application.DTOs.Admin;

public class ChangeAdminPasswordRequest
{
    /// <summary>Needed to change one's own password.</summary>
    public string? CurrentPassword { get; set; }
    public string NewPassword { get; set; } = string.Empty;
}
