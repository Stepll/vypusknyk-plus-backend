namespace VypusknykPlus.Application.Entities;

/// <summary>Second factor and known devices of an admin. A separate table, because the super admin (AdminId 0) has no row in Admins.</summary>
public class AdminSecurity
{
    public long AdminId { get; set; }

    /// <summary>Secret of the authenticator app, encrypted by AdminSecrets. Set before the first code is confirmed.</summary>
    public string? Secret { get; set; }
    public bool IsEnabled { get; set; }

    /// <summary>Time step of the last accepted code: a code works once.</summary>
    public long LastStep { get; set; }

    public List<string> RecoveryHashes { get; set; } = [];
    public List<string> DeviceHashes { get; set; } = [];
}
