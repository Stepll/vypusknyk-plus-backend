using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public record PatchAdminInfoRequest(string? FullName, string? Email);

/// <param name="Devices">Browsers this admin has signed in from.</param>
/// <param name="FailedLogins">For the last 30 days.</param>
public record AdminSecurityInfo(bool TwoFactorEnabled, int RecoveryCodesLeft, int Devices, int FailedLogins, List<AdminMcpTokenInfo> Tokens);

public interface IAdminProfileService
{
    Task<AdminSecurityInfo> GetSecurityAsync(long id);
    /// <param name="kind">actions: what the admin did; logins: sign-ins; account: what was done to the account itself.</param>
    Task<PagedResponse<AuditLogResponse>> GetLogsAsync(long id, string kind, int page, int pageSize);
    Task ChangeInfoAsync(long actorId, long id, PatchAdminInfoRequest request);
}

/// <summary>What the page of one admin shows besides the name and role.</summary>
public class AdminProfileService(AppDbContext db, IAdminAccessService access, IAdminMcpTokenService tokens, AdminSecrets secrets) : IAdminProfileService
{
    private static readonly string[] LoginActions = ["Login", "LoginFailed"];

    public async Task<AdminSecurityInfo> GetSecurityAsync(long id)
    {
        var security = await db.AdminSecurities.AsNoTracking().FirstOrDefaultAsync(s => s.AdminId == id);
        var since = DateTime.UtcNow.AddDays(-30);
        var failed = await db.AuditLogs.CountAsync(l => l.AdminId == id && l.Action == "LoginFailed" && l.CreatedAt >= since);
        return new(security?.IsEnabled ?? false, security?.RecoveryHashes.Count ?? 0, security?.DeviceHashes.Count ?? 0, failed, await tokens.ListAsync(id));
    }

    public async Task<PagedResponse<AuditLogResponse>> GetLogsAsync(long id, string kind, int page, int pageSize)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var logs = db.AuditLogs.AsNoTracking();
        logs = kind switch
        {
            "actions" => logs.Where(l => l.AdminId == id && !LoginActions.Contains(l.Action)),
            "logins" => logs.Where(l => l.AdminId == id && LoginActions.Contains(l.Action)),
            "account" => logs.Where(l => l.EntityType == nameof(Admin) && l.EntityId == id && !LoginActions.Contains(l.Action)),
            _ => throw new ArgumentException("Невідомий вид журналу"),
        };
        return new PagedResponse<AuditLogResponse>
        {
            Total = await logs.CountAsync(),
            Page = page,
            PageSize = pageSize,
            Items = await logs.OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id).Skip((page - 1) * pageSize).Take(pageSize)
                .Select(l => new AuditLogResponse
                {
                    Id = l.Id, AdminId = l.AdminId, AdminName = l.AdminName, EntityType = l.EntityType, EntityId = l.EntityId,
                    Action = l.Action, ChangesJson = l.ChangesJson, CreatedAt = l.CreatedAt,
                })
                .ToListAsync(),
        };
    }

    public async Task ChangeInfoAsync(long actorId, long id, PatchAdminInfoRequest request)
    {
        var isSuperAdmin = (await access.GetAsync(actorId))?.IsSuperAdmin ?? false;
        if (!isSuperAdmin && actorId != id) throw new ForbiddenException("Змінювати дані іншого адміна може лише SuperAdmin");
        // The address is the sign-in name and gets the letters about new devices, so a stolen session must not move it
        if (!isSuperAdmin && request.Email is not null) throw new ForbiddenException("Змінювати email адміна може лише SuperAdmin");

        var admin = await db.Admins.FirstOrDefaultAsync(a => a.Id == id) ?? throw new KeyNotFoundException($"Адміна {id} не знайдено");
        if (request.FullName is not null)
        {
            var name = request.FullName.Trim();
            if (name.Length is 0 or > 100) throw new ArgumentException("Ім'я має містити від 1 до 100 символів");
            admin.FullName = name;
        }
        if (request.Email is not null)
        {
            var email = request.Email.Trim();
            var lower = email.ToLowerInvariant();
            if (email.Length > 200 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
                throw new ArgumentException("Невірний формат email");
            // The admin from the server settings is looked for first at sign-in
            if (string.Equals(email, secrets.SuperAdminEmail, StringComparison.OrdinalIgnoreCase)
                || await db.Admins.AnyAsync(a => a.Id != id && a.Email.ToLower() == lower))
                throw new ArgumentException("Адмін із таким email уже є");
            admin.Email = email;
        }
        if (db.Entry(admin).State != EntityState.Modified) return;
        admin.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }
}
