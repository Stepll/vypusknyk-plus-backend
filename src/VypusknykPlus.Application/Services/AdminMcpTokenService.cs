using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

/// <param name="IsActive">False after a change of the password or role, or after a long time without use.</param>
public record AdminMcpTokenInfo(long Id, string Name, DateTime CreatedAt, DateTime? LastUsedAt, bool IsActive);
public record AdminMcpTokenCreated(long Id, string Token);
public record CreateAdminMcpTokenRequest(string? Name, string? Password);

public interface IAdminMcpTokenService
{
    Task<List<AdminMcpTokenInfo>> ListAsync(long adminId);
    Task<AdminMcpTokenCreated> CreateAsync(long adminId, CreateAdminMcpTokenRequest request);
    /// <param name="actorId">Who revokes it, when that is not the owner.</param>
    Task RevokeAsync(long adminId, long id, long? actorId = null);
    /// <summary>Current rights of the owner, or null when the token opens nothing.</summary>
    Task<(AdminAccess Access, string AdminName)?> FindAsync(string? token);
}

public class AdminMcpTokenService(AppDbContext db, IAdminAccessService access, IAdminAuthService auth) : IAdminMcpTokenService
{
    public const string Prefix = "vp_";
    private const int MaxPerAdmin = 10;
    private static readonly TimeSpan UnusedFor = TimeSpan.FromDays(90);

    public async Task<List<AdminMcpTokenInfo>> ListAsync(long adminId)
    {
        var stamp = (await access.GetAsync(adminId))?.Stamp;
        return (await db.AdminMcpTokens.AsNoTracking().Where(t => t.AdminId == adminId).OrderByDescending(t => t.Id).ToListAsync())
            .Select(t => new AdminMcpTokenInfo(t.Id, t.Name, t.CreatedAt, t.LastUsedAt, IsActive(t, stamp))).ToList();
    }

    public async Task<AdminMcpTokenCreated> CreateAsync(long adminId, CreateAdminMcpTokenRequest request)
    {
        // It lives much longer than a session and needs no second factor, so an open panel alone must not be enough to make one
        await auth.CheckPasswordAsync(adminId, request.Password);
        var name = string.IsNullOrWhiteSpace(request.Name) ? "Claude" : request.Name.Trim();
        if (name.Length > 60) throw new ArgumentException("Назва задовга, можна до 60 символів");
        if (await db.AdminMcpTokens.CountAsync(t => t.AdminId == adminId) >= MaxPerAdmin)
            throw new ArgumentException($"Можна мати до {MaxPerAdmin} посилань. Відкличте непотрібне");

        var token = Prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var row = new AdminMcpToken
        {
            AdminId = adminId, Name = name, TokenHash = TokenHash.Of(token), Stamp = (await access.GetAsync(adminId))!.Stamp, CreatedAt = DateTime.UtcNow,
        };
        db.AdminMcpTokens.Add(row);
        await LogAsync(adminId, null, name);
        await db.SaveChangesAsync();
        return new(row.Id, token);
    }

    public async Task RevokeAsync(long adminId, long id, long? actorId = null)
    {
        var row = await db.AdminMcpTokens.FirstOrDefaultAsync(t => t.Id == id && t.AdminId == adminId)
            ?? throw new KeyNotFoundException("Посилання не знайдено");
        db.AdminMcpTokens.Remove(row);
        await LogAsync(adminId, row.Name, null, actorId);
        await db.SaveChangesAsync();
    }

    public async Task<(AdminAccess Access, string AdminName)?> FindAsync(string? token)
    {
        if (token is null || !token.StartsWith(Prefix, StringComparison.Ordinal) || token.Length > 100) return null;
        var hash = TokenHash.Of(token);
        var row = await db.AdminMcpTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == hash);
        if (row is null || await access.GetAsync(row.AdminId) is not { } owner || !IsActive(row, owner.Stamp)) return null;

        var now = DateTime.UtcNow;
        if (row.LastUsedAt is null || now - row.LastUsedAt > TimeSpan.FromMinutes(5))
        {
            // Revoked at this very moment: nothing to update and nothing to open
            var used = await db.AdminMcpTokens.FirstOrDefaultAsync(t => t.Id == row.Id);
            if (used is null) return null;
            used.LastUsedAt = now;
            await db.SaveChangesAsync();
        }
        return (owner, await NameAsync(row.AdminId));
    }

    private static bool IsActive(AdminMcpToken token, string? stamp) =>
        token.Stamp == stamp && DateTime.UtcNow - (token.LastUsedAt ?? token.CreatedAt) < UnusedFor;

    private async Task<string> NameAsync(long adminId) =>
        adminId == 0 ? "Super Admin" : await db.Admins.Where(a => a.Id == adminId).Select(a => a.FullName).FirstOrDefaultAsync() ?? "";

    private async Task LogAsync(long adminId, string? before, string? after, long? actorId = null) => db.AuditLogs.Add(new AuditLog
    {
        AdminId = actorId ?? adminId, AdminName = await NameAsync(actorId ?? adminId), EntityType = nameof(Admin), EntityId = adminId, Action = "Update",
        ChangesJson = JsonSerializer.Serialize(new[] { new { field = "McpToken", old = before, @new = after } }), CreatedAt = DateTime.UtcNow,
    });
}
