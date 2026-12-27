namespace VypusknykPlus.Application.DTOs.Admin;

public class AdminLoginRequest
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;

    /// <summary>Code of the authenticator app or a recovery code.</summary>
    public string? Code { get; set; }

    /// <summary>Random ID that the browser keeps, to notice a sign-in from a new device.</summary>
    public string? Device { get; set; }
}
