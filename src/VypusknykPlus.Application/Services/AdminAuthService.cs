using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public class AdminAuthService : IAdminAuthService
{
    private const long SuperAdminId = 0;
    private const string SuperAdminName = "Super Admin";
    private const int MaxDevices = 20;

    // Checked for an unknown e-mail, so that the answer takes the same time
    private static readonly string NobodyHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString());

    private readonly AppDbContext _db;
    private readonly JwtSettings _jwt;
    private readonly AttemptLimiter _attempts;
    private readonly AdminSecrets _secrets;
    private readonly IBackgroundTaskRunner _background;

    public AdminAuthService(AppDbContext db, IOptions<JwtSettings> jwt, AttemptLimiter attempts, AdminSecrets secrets, IBackgroundTaskRunner background)
    {
        _db = db;
        _jwt = jwt.Value;
        _attempts = attempts;
        _secrets = secrets;
        _background = background;
    }

    public async Task<AdminAuthResponse> LoginAsync(AdminLoginRequest request, AdminClient client)
    {
        _attempts.AddLogin("admin", request.Email);

        // Super admin from env vars has no row in Admins
        var isEnvAdmin = !string.IsNullOrWhiteSpace(_secrets.SuperAdminEmail) &&
            string.Equals(request.Email, _secrets.SuperAdminEmail, StringComparison.OrdinalIgnoreCase);
        var admin = isEnvAdmin ? null : await _db.Admins.Include(a => a.Role).FirstOrDefaultAsync(a => a.Email == request.Email);

        var passwordOk = isEnvAdmin
            ? _secrets.IsSuperAdminPassword(request.Password)
            : BCrypt.Net.BCrypt.Verify(request.Password, admin?.PasswordHash ?? NobodyHash) && admin is not null;
        if (!isEnvAdmin && admin is null) throw new UnauthorizedAccessException("Невірний email або пароль");

        var (id, email, name) = admin is null ? (SuperAdminId, _secrets.SuperAdminEmail!, SuperAdminName) : (admin.Id, admin.Email, admin.FullName);
        if (!passwordOk)
        {
            await LogAsync("LoginFailed", id, name, client, "Невірний пароль");
            throw new UnauthorizedAccessException("Невірний email або пароль");
        }

        var security = await _db.AdminSecurities.FirstOrDefaultAsync(s => s.AdminId == id);
        if (security?.IsEnabled == true)
        {
            if (string.IsNullOrWhiteSpace(request.Code)) return new AdminAuthResponse { TwoFactorRequired = true };
            if (!UseCode(security, request.Code))
            {
                await LogAsync("LoginFailed", id, name, client, "Невірний код");
                throw new UnauthorizedAccessException("Невірний код. Введіть новий код із застосунку або резервний код");
            }
        }

        _attempts.Reset("admin", request.Email);
        if (admin is not null) admin.LastLoginAt = DateTime.UtcNow;
        var isNewDevice = RememberDevice(security, id, request.Device);
        await LogAsync("Login", id, name, client, isNewDevice ? "Новий пристрій" : null);
        if (isNewDevice) SendNewDeviceLetter(email, name, client);

        var isSuperAdmin = admin is null || (admin.Role?.IsSuperAdmin ?? false);
        var stamp = admin is null ? _secrets.SuperAdminStamp : _secrets.Stamp(admin.PasswordHash, admin.RoleId);
        return new AdminAuthResponse
        {
            Id = id,
            Email = email,
            FullName = name,
            IsSuperAdmin = isSuperAdmin,
            TwoFactorEnabled = security?.IsEnabled ?? false,
            Token = GenerateToken(id, email, name, admin?.Role, isSuperAdmin, stamp),
            Role = MapRoleInfo(admin?.Role),
        };
    }

    public async Task CheckPasswordAsync(long adminId, string? password)
    {
        _attempts.AddLogin("admin-password", adminId.ToString());
        var ok = adminId == SuperAdminId
            ? _secrets.IsSuperAdminPassword(password)
            : await _db.Admins.Where(a => a.Id == adminId).Select(a => a.PasswordHash).FirstOrDefaultAsync() is { } hash
                && BCrypt.Net.BCrypt.Verify(password ?? "", hash);
        if (!ok) throw new ArgumentException("Невірний поточний пароль");
        _attempts.Reset("admin-password", adminId.ToString());
    }

    public async Task<AdminTwoFactorStatus> GetTwoFactorAsync(long adminId)
    {
        var security = await _db.AdminSecurities.AsNoTracking().FirstOrDefaultAsync(s => s.AdminId == adminId);
        return new AdminTwoFactorStatus(security?.IsEnabled ?? false, security?.RecoveryHashes.Count ?? 0);
    }

    public async Task<AdminTwoFactorSetup> SetupTwoFactorAsync(long adminId, string? password)
    {
        await CheckPasswordAsync(adminId, password);
        var security = await _db.AdminSecurities.FirstOrDefaultAsync(s => s.AdminId == adminId);
        if (security?.IsEnabled == true) throw new ArgumentException("Двофакторний вхід уже увімкнено");
        if (security is null) _db.AdminSecurities.Add(security = new AdminSecurity { AdminId = adminId });

        var secret = RandomNumberGenerator.GetBytes(20);
        security.Secret = _secrets.Encrypt(secret, adminId);
        security.LastStep = 0;
        await _db.SaveChangesAsync();

        var email = adminId == SuperAdminId
            ? _secrets.SuperAdminEmail
            : await _db.Admins.Where(a => a.Id == adminId).Select(a => a.Email).FirstAsync();
        var text = Totp.Base32(secret);
        var issuer = Uri.EscapeDataString("Випускник+");
        return new AdminTwoFactorSetup(text, $"otpauth://totp/{issuer}:{Uri.EscapeDataString(email!)}?secret={text}&issuer={issuer}");
    }

    public async Task<AdminRecoveryCodes> EnableTwoFactorAsync(long adminId, string? code)
    {
        _attempts.AddLogin("admin-code", adminId.ToString());
        var security = await _db.AdminSecurities.FirstOrDefaultAsync(s => s.AdminId == adminId);
        if (security?.Secret is null || security.IsEnabled) throw new ArgumentException("Почніть налаштування спочатку");
        security.RecoveryHashes = [];
        if (!UseCode(security, code)) throw new ArgumentException("Код не підійшов. Перевірте час на телефоні й введіть новий код");

        // 10 characters of 32 kinds each, shown once
        var codes = Enumerable.Range(0, 10).Select(_ => Totp.Base32(RandomNumberGenerator.GetBytes(7))[..10])
            .Select(c => $"{c[..5]}-{c[5..]}").ToList();
        security.RecoveryHashes = codes.Select(RecoveryHash).ToList();
        security.IsEnabled = true;
        await LogTwoFactorAsync(adminId, adminId, true);
        _attempts.Reset("admin-code", adminId.ToString());
        return new AdminRecoveryCodes(codes);
    }

    public async Task DisableTwoFactorAsync(long adminId, string? password, string? code)
    {
        await CheckPasswordAsync(adminId, password);
        _attempts.AddLogin("admin-code", adminId.ToString());
        var security = await _db.AdminSecurities.FirstOrDefaultAsync(s => s.AdminId == adminId);
        if (security?.IsEnabled != true) return;
        if (!UseCode(security, code)) throw new ArgumentException("Невірний код");
        await SwitchOffAsync(security, adminId);
        _attempts.Reset("admin-code", adminId.ToString());
    }

    public async Task ResetTwoFactorAsync(long actorId, long adminId)
    {
        // Otherwise a stolen session could switch off the second factor of its owner
        if (actorId == adminId) throw new ArgumentException("Свій двофакторний вхід вимикайте паролем і кодом");
        if (adminId == SuperAdminId) throw new ForbiddenException("Двофакторний вхід головного адміна тут не скидається");
        var security = await _db.AdminSecurities.FirstOrDefaultAsync(s => s.AdminId == adminId);
        if (security?.IsEnabled == true) await SwitchOffAsync(security, actorId);
    }

    private async Task SwitchOffAsync(AdminSecurity security, long actorId)
    {
        security.IsEnabled = false;
        security.Secret = null;
        security.RecoveryHashes = [];
        await LogTwoFactorAsync(actorId, security.AdminId, false);
    }

    /// <summary>Accepts a code once. The caller saves the change.</summary>
    private bool UseCode(AdminSecurity security, string? text)
    {
        var code = new string((text ?? "").Where(char.IsLetterOrDigit).ToArray());
        if (code.Length == 6 && security.Secret is not null && _secrets.Decrypt(security.Secret, security.AdminId) is { } secret &&
            Totp.Match(secret, code, security.LastStep, DateTime.UtcNow) is { } step)
        {
            security.LastStep = step;
            return true;
        }

        var hash = RecoveryHash(code);
        if (!security.RecoveryHashes.Contains(hash)) return false;
        security.RecoveryHashes = security.RecoveryHashes.Where(h => h != hash).ToList();
        return true;
    }

    private string RecoveryHash(string code) => _secrets.Hash("recovery", code.Replace("-", "").ToUpperInvariant());

    /// <summary>True when the browser has not been used by this admin before. The caller saves the change.</summary>
    private bool RememberDevice(AdminSecurity? security, long adminId, string? device)
    {
        if (string.IsNullOrWhiteSpace(device)) return true;
        var hash = _secrets.Hash("device", device);
        if (security?.DeviceHashes.Contains(hash) == true) return false;
        if (security is null) _db.AdminSecurities.Add(security = new AdminSecurity { AdminId = adminId });
        security.DeviceHashes = security.DeviceHashes.Append(hash).TakeLast(MaxDevices).ToList();
        return true;
    }

    private void SendNewDeviceLetter(string email, string name, AdminClient client)
    {
        static string Text(string? value) => WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(value) ? "невідомо" : value);
        var body = $"""
            <p>Вітаємо, {Text(name)}!</p>
            <p>У адмінку Випускник+ увійшли з нового пристрою.</p>
            <p>Час (UTC): {DateTime.UtcNow:dd.MM.yyyy HH:mm}<br>IP-адреса: {Text(client.Ip)}<br>Браузер: {Text(Short(client.Browser))}</p>
            <p>Якщо це були не ви, одразу змініть пароль: усі відкриті сесії закриються.</p>
            """;
        _ = _background.Run("new admin device email", sp => sp.GetRequiredService<IEmailService>()
            .SendRawEmailAsync(email, "Вхід в адмінку з нового пристрою", body));
    }

    private static string? Short(string? text) => text?.Length > 200 ? text[..200] : text;

    /// <summary>Saves everything changed so far together with the record.</summary>
    private async Task LogAsync(string action, long id, string name, AdminClient client, string? note)
    {
        var details = new Dictionary<string, string?> { ["Ip"] = client.Ip, ["Browser"] = Short(client.Browser), ["Note"] = note };
        AddLog(action, id, id, name, JsonSerializer.Serialize(details.Where(d => !string.IsNullOrEmpty(d.Value)).ToDictionary(d => d.Key, d => d.Value)));
        await _db.SaveChangesAsync();
    }

    private async Task LogTwoFactorAsync(long actorId, long adminId, bool enabled)
    {
        var name = actorId == SuperAdminId
            ? SuperAdminName
            : await _db.Admins.Where(a => a.Id == actorId).Select(a => a.FullName).FirstOrDefaultAsync() ?? "";
        AddLog("Update", adminId, actorId, name, JsonSerializer.Serialize(new[]
        {
            new { field = "TwoFactor", old = enabled ? "ні" : "так", @new = enabled ? "так" : "ні" }
        }));
        await _db.SaveChangesAsync();
    }

    private void AddLog(string action, long entityId, long actorId, string actorName, string changes) => _db.AuditLogs.Add(new AuditLog
    {
        AdminId = actorId, AdminName = actorName, EntityType = nameof(Admin), EntityId = entityId,
        Action = action, ChangesJson = changes, CreatedAt = DateTime.UtcNow,
    });

    private string GenerateToken(long id, string email, string fullName, Role? role, bool isSuperAdmin, string stamp)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.Key));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, id.ToString()),
            new(ClaimTypes.Email, email),
            new(ClaimTypes.Name, fullName),
            new(ClaimTypes.Role, "Admin"),
            new(AdminAccess.StampClaim, stamp),
            new("isSuperAdmin", isSuperAdmin.ToString().ToLower()),
        };

        if (role is not null)
        {
            claims.Add(new Claim("roleId", role.Id.ToString()));
            claims.Add(new Claim("roleName", role.Name));
            claims.Add(new Claim("roleColor", role.Color));
            claims.Add(new Claim("pages", JsonSerializer.Serialize(role.Pages)));
        }

        var token = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddHours(8),
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static RoleInfo? MapRoleInfo(Role? r) => r is null ? null : new RoleInfo
    {
        Id = r.Id,
        Name = r.Name,
        Color = r.Color,
        IsSuperAdmin = r.IsSuperAdmin,
        Pages = r.Pages,
    };
}
