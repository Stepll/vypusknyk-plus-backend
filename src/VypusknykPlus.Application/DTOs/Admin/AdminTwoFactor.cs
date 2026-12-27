namespace VypusknykPlus.Application.DTOs.Admin;

public record AdminTwoFactorStatus(bool IsEnabled, int RecoveryCodesLeft);
/// <summary>Uri goes into the QR code, Secret is for typing by hand.</summary>
public record AdminTwoFactorSetup(string Secret, string Uri);
public record AdminRecoveryCodes(IReadOnlyList<string> Codes);

public class AdminTwoFactorRequest
{
    public string? Password { get; set; }
    public string? Code { get; set; }
}
