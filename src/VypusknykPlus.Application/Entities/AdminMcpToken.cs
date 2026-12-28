namespace VypusknykPlus.Application.Entities;

/// <summary>Personal key with which an admin connects an AI assistant to the panel. No foreign key: the super admin (AdminId 0) has no row in Admins.</summary>
public class AdminMcpToken
{
    public long Id { get; set; }
    public long AdminId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>The token itself is shown once and not kept.</summary>
    public string TokenHash { get; set; } = string.Empty;
    /// <summary>AdminAccess.Stamp at the time of creation: a changed password or role ends the token, like a session.</summary>
    public string Stamp { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}
