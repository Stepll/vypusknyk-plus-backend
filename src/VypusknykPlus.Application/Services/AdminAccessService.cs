using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;

namespace VypusknykPlus.Application.Services;

public record AdminAccess(long AdminId, bool IsSuperAdmin, IReadOnlyCollection<string> Pages, string Stamp = "")
{
    public const string StampClaim = "stamp";

    public bool Can(string page) => IsSuperAdmin || Pages.Contains(page);

    /// <summary>False for a token given before the password or the role was changed.</summary>
    public bool IsCurrent(System.Security.Claims.ClaimsPrincipal user) => user.FindFirst(StampClaim)?.Value == Stamp;
}

public interface IAdminAccessService
{
    /// <summary>Current rights read from the database, or null if the admin no longer exists.</summary>
    Task<AdminAccess?> GetAsync(long adminId);
    Task EnsureCanAssignRoleAsync(long actorId, long? roleId);
    Task EnsureCanDeleteAdminAsync(long actorId, long targetId);
    Task EnsureCanChangePasswordAsync(long actorId, long targetId);
    Task EnsureCanChangeRoleOfAdminAsync(long actorId);
    Task EnsureCanSaveRoleAsync(long actorId, long? roleId, IEnumerable<string> newPages);
}

public class AdminAccessService(AppDbContext db, AdminSecrets secrets) : IAdminAccessService
{
    // Virtual super admin from env vars, has no row in Admins
    private const long EnvSuperAdminId = 0;

    public async Task<AdminAccess?> GetAsync(long adminId)
    {
        if (adminId == EnvSuperAdminId)
            return new AdminAccess(adminId, true, [], secrets.SuperAdminStamp);

        var admin = await db.Admins.AsNoTracking()
            .Include(a => a.Role)
            .FirstOrDefaultAsync(a => a.Id == adminId);

        return admin is null
            ? null
            : new AdminAccess(adminId, admin.Role?.IsSuperAdmin ?? false, admin.Role?.Pages ?? [],
                secrets.Stamp(admin.PasswordHash, admin.RoleId));
    }

    public async Task EnsureCanAssignRoleAsync(long actorId, long? roleId)
    {
        var actor = await RequireAsync(actorId);
        if (actor.IsSuperAdmin || roleId is null) return;

        var role = await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roleId)
            ?? throw new ArgumentException("Роль не знайдено");
        if (role.IsSuperAdmin || !role.Pages.All(actor.Can))
            throw new ForbiddenException("Не можна призначити роль із ширшими правами, ніж ваші");
    }

    public async Task EnsureCanDeleteAdminAsync(long actorId, long targetId)
    {
        var actor = await RequireAsync(actorId);
        if (actor.IsSuperAdmin) return;

        var target = await GetAsync(targetId);
        if (target is not null && (target.IsSuperAdmin || !target.Pages.All(actor.Can)))
            throw new ForbiddenException("Не можна видалити адміна з ширшими правами, ніж ваші");
    }

    public async Task EnsureCanChangePasswordAsync(long actorId, long targetId)
    {
        var actor = await RequireAsync(actorId);
        if (!actor.IsSuperAdmin && actorId != targetId)
            throw new ForbiddenException("Змінювати чужий пароль може лише SuperAdmin");
    }

    public async Task EnsureCanChangeRoleOfAdminAsync(long actorId)
    {
        if (!(await RequireAsync(actorId)).IsSuperAdmin)
            throw new ForbiddenException("Змінювати роль адміна може лише SuperAdmin");
    }

    public async Task EnsureCanSaveRoleAsync(long actorId, long? roleId, IEnumerable<string> newPages)
    {
        var actor = await RequireAsync(actorId);
        if (actor.IsSuperAdmin) return;

        var existingPages = roleId is null
            ? []
            : await db.Roles.AsNoTracking().Where(r => r.Id == roleId).Select(r => r.Pages).FirstOrDefaultAsync() ?? [];

        if (!newPages.Concat(existingPages).All(actor.Can))
            throw new ForbiddenException("Не можна змінювати роль із ширшими правами, ніж ваші");
    }

    private async Task<AdminAccess> RequireAsync(long adminId) =>
        await GetAsync(adminId) ?? throw new ForbiddenException("Обліковий запис адміна недоступний");
}
