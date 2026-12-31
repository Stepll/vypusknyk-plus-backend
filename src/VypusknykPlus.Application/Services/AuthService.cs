using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Auth;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public class AuthService : IAuthService
{
    private static readonly TimeSpan SameTokenGrace = TimeSpan.FromSeconds(60);

    private readonly AppDbContext _db;
    private readonly JwtSettings _jwt;
    private readonly IBackgroundTaskRunner _background;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IGoogleAccounts _google;
    private readonly AttemptLimiter _attempts;
    private readonly ILogger<AuthService> _logger;

    public AuthService(AppDbContext db, IOptions<JwtSettings> jwt, IBackgroundTaskRunner background, IServiceScopeFactory scopeFactory,
        IGoogleAccounts google, AttemptLimiter attempts, ILogger<AuthService> logger)
    {
        _db = db;
        _jwt = jwt.Value;
        _background = background;
        _scopeFactory = scopeFactory;
        _google = google;
        _attempts = attempts;
        _logger = logger;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request)
    {
        _attempts.AddLogin("login", request.Email);
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == request.Email && !u.IsGuest);

        if (user is null || user.PasswordHash is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            throw new UnauthorizedAccessException("Невірний email або пароль");

        _attempts.Reset("login", request.Email);
        _logger.LogInformation("User {UserId} logged in", user.Id);

        ClaimOrdersByEmail(user.Id);

        return await ToAuthResponse(user);
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request)
    {
        if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == request.Email && !u.IsGuest))
            throw new ArgumentException("Користувач з таким email вже існує");

        var phone = PhoneNumber.Normalize(request.Phone);
        await TakePhoneAsync(phone, null);

        // Always a new account: the phone is not confirmed, so it must not open the guest's orders.
        // The buyer gets them by the token of the same device or after confirming the e-mail.
        var user = new User
        {
            Email = request.Email,
            FullName = request.FullName,
            Phone = phone,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        _logger.LogInformation("New user registered: {UserId}", user.Id);

        var capturedId = user.Id;
        var capturedEmail = user.Email!;
        var capturedFullName = user.FullName;

        _ = _background.Run("activation email", sp => SendActivationEmailAsync(sp, capturedId, capturedEmail, capturedFullName));

        var notifContext = new Dictionary<string, string>
        {
            ["fullName"] = capturedFullName,
            ["email"] = capturedEmail,
            ["phone"] = phone ?? "",
            ["registrationDate"] = DateTime.UtcNow.ToString("dd.MM.yyyy HH:mm"),
        };
        _ = _background.Run("new user notification", sp => sp.GetRequiredService<INotificationService>()
            .OnNewUserAsync(capturedId, notifContext));

        CheckTasks(capturedId, new() { IsRegistration = true, IsProfileUpdated = true });

        return await ToAuthResponse(user);
    }

    public async Task<User> RegisterFromTelegramAsync(User? guest, string? fullName, string? phone, bool phoneVerified, string? email)
    {
        fullName = fullName?.Trim() ?? "";
        if (fullName.Length is 0 or > PersonName.MaxLength) throw new ArgumentException("Вкажіть ім'я та прізвище");
        if (!PersonName.IsSafe(fullName)) throw new ArgumentException(PersonName.FormatMessage);
        email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        if (email is not null)
        {
            if (email.Length > 256 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email) || email.Any(char.IsWhiteSpace))
                throw new ArgumentException("Невалідний email");
            if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email != null && u.Email.ToLower() == email.ToLower()))
                throw new ArgumentException("Користувач з таким email вже існує");
            if (!_attempts.TryAdd("mail", email, 3, TimeSpan.FromMinutes(15))) throw new TooManyRequestsException();
        }
        phone = PhoneNumber.Normalize(phone);
        await TakePhoneAsync(phone, guest?.Id);

        var now = DateTime.UtcNow;
        var user = guest is { IsGuest: true } ? guest : new User { CreatedAt = now };
        if (user != guest) _db.Users.Add(user);
        (user.IsGuest, user.FullName, user.Phone, user.IsPhoneVerified, user.Email, user.UpdatedAt) = (false, fullName, phone, phone is not null && phoneVerified, email, now);
        await _db.SaveChangesAsync();
        _logger.LogInformation("New user registered in the Telegram bot: {UserId}", user.Id);

        var id = user.Id;
        if (email is not null)
        {
            var secret = GenerateSecureToken();
            _db.PasswordResetTokens.Add(new PasswordResetToken { Token = TokenHash.Of(secret), ExpiresAt = now.AddHours(24), CreatedAt = now, UserId = id, KeepsTelegram = true });
            await _db.SaveChangesAsync();
            _ = _background.Run("telegram registration email", sp => sp.GetRequiredService<IEmailService>().SendTelegramRegistrationEmailAsync(email, fullName, secret));
        }
        var context = new Dictionary<string, string>
        {
            ["fullName"] = fullName, ["email"] = email ?? "", ["phone"] = phone ?? "", ["registrationDate"] = now.ToString("dd.MM.yyyy HH:mm"),
        };
        _ = _background.Run("new user notification", sp => sp.GetRequiredService<INotificationService>().OnNewUserAsync(id, context));
        CheckTasks(id, new() { IsRegistration = true, IsProfileUpdated = true });
        return user;
    }

    /// <summary>The bot opens the account like a session, so it ends together with the sessions.</summary>
    private async Task DisconnectTelegramAsync(long userId)
    {
        foreach (var account in await _db.TelegramAccounts.Where(a => a.UserId == userId).ToListAsync()) account.UserId = null;
    }

    /// <summary>
    /// The phone is unique in the database, deleted users included. A guest gives it up to an account:
    /// the guest's orders keep the phone of the recipient and stay with the guest.
    /// </summary>
    private async Task TakePhoneAsync(string? phone, long? userId)
    {
        if (phone is null) return;
        var owner = await _db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Phone == phone && u.Id != userId);
        if (owner is null) return;
        if (!owner.IsGuest)
            throw new ArgumentException("Цей номер телефону вже використовується. Вкажіть інший або зверніться до нас");

        owner.Phone = null;
        owner.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    private void ClaimOrdersByEmail(long userId) =>
        _ = _background.Run("claim guest orders", sp => sp.GetRequiredService<IOrderService>().ClaimGuestOrdersAsync(userId, null));

    private async Task SendActivationEmailInNewScopeAsync(long userId, string email, string fullName)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        await SendActivationEmailAsync(scope.ServiceProvider, userId, email, fullName);
    }

    private static async Task SendActivationEmailAsync(IServiceProvider services, long userId, string email, string fullName)
    {
        var db = services.GetRequiredService<AppDbContext>();
        var emailService = services.GetRequiredService<IEmailService>();

        var oldTokens = await db.EmailVerificationTokens
            .Where(t => t.UserId == userId && !t.IsUsed)
            .ToListAsync();
        foreach (var t in oldTokens)
            t.IsUsed = true;

        var secret = GenerateSecureToken();
        var token = new EmailVerificationToken
        {
            Token = TokenHash.Of(secret),
            ExpiresAt = DateTime.UtcNow.AddHours(24),
            CreatedAt = DateTime.UtcNow,
            UserId = userId
        };

        db.EmailVerificationTokens.Add(token);
        await db.SaveChangesAsync();

        await emailService.SendActivationEmailAsync(email, fullName, secret);
    }

    public async Task SendActivationEmailForUserAsync(User user)
    {
        if (user.Email is null) return;
        await SendActivationEmailInNewScopeAsync(user.Id, user.Email, user.FullName);
    }

    public async Task ResendActivationEmailAsync(long userId)
    {
        var user = await _db.Users.FindAsync(userId);
        if (user is null || user.Email is null) return;
        if (!_attempts.TryAdd("mail", user.Email, 3, TimeSpan.FromMinutes(15))) throw new TooManyRequestsException();
        await SendActivationEmailInNewScopeAsync(user.Id, user.Email, user.FullName);
    }

    public async Task VerifyEmailAsync(string token)
    {
        var hash = TokenHash.Of(token);
        var verToken = await _db.EmailVerificationTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.Token == hash);

        if (verToken is null || !verToken.IsValid)
            throw new ArgumentException("Невалідне або протерміноване посилання підтвердження");

        verToken.IsUsed = true;
        verToken.User.IsEmailVerified = true;
        verToken.User.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        var verifiedUserId = verToken.User.Id;
        CheckTasks(verifiedUserId, new() { IsEmailVerified = true });
        ClaimOrdersByEmail(verifiedUserId);

        _logger.LogInformation("Email verified for user {UserId}", verToken.User.Id);
    }

    public async Task<AuthResponse> RefreshTokenAsync(RefreshTokenRequest request)
    {
        var hash = TokenHash.Of(request.RefreshToken);
        var storedToken = await _db.RefreshTokens
            .Include(rt => rt.User)
            .FirstOrDefaultAsync(rt => rt.Token == hash);

        if (storedToken is null)
            throw new UnauthorizedAccessException("Невалідний refresh token");

        if (storedToken.IsExpired)
            throw new UnauthorizedAccessException("Refresh token протермінований");

        if (storedToken.IsRevoked)
        {
            var alive = await _db.RefreshTokens
                .Where(rt => rt.Family == storedToken.Family && !rt.IsRevoked)
                .ToListAsync();

            // Two tabs may send the same token at once. No live token in the family means that the session was ended
            if (alive.Count == 0 || storedToken.RotatedAt is null || DateTime.UtcNow - storedToken.RotatedAt > SameTokenGrace)
            {
                // An old token came back: either the buyer or a thief holds the copy, so neither keeps the session
                foreach (var token in alive) token.IsRevoked = true;
                await _db.SaveChangesAsync();
                _logger.LogWarning("Used refresh token came back for user {UserId}, {Count} sessions ended", storedToken.UserId, alive.Count);
                throw new UnauthorizedAccessException("Refresh token відкликано");
            }
        }
        else
        {
            storedToken.IsRevoked = true;
            storedToken.RotatedAt = DateTime.UtcNow;
        }

        // Generate new tokens (rotation)
        var response = await ToAuthResponse(storedToken.User, storedToken.Family);

        _logger.LogInformation("Refresh token rotated for user {UserId}", storedToken.UserId);

        return response;
    }

    public async Task<AuthResponse> UpdateProfileAsync(long userId, UpdateProfileRequest request)
    {
        var user = await _db.Users.FindAsync(userId)
            ?? throw new KeyNotFoundException("Користувача не знайдено");

        var phone = PhoneNumber.Normalize(request.Phone);
        if (phone != user.Phone) await TakePhoneAsync(phone, userId);

        user.FullName = request.FullName;
        user.Phone = phone;
        user.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        CheckTasks(userId, new() { IsProfileUpdated = true });

        return await ToAuthResponse(user);
    }

    public async Task<AuthResponse> ChangePasswordAsync(long userId, ChangePasswordRequest request)
    {
        var user = await _db.Users.FindAsync(userId)
            ?? throw new KeyNotFoundException("Користувача не знайдено");

        _attempts.AddLogin("password", userId.ToString());
        if (user.PasswordHash is null || !BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
            throw new ArgumentException("Невірний поточний пароль"); // not a 401: the session is fine

        _attempts.Reset("password", userId.ToString());
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;

        // Revoke all refresh tokens on password change
        var tokens = await _db.RefreshTokens
            .Where(rt => rt.UserId == userId && !rt.IsRevoked)
            .ToListAsync();

        foreach (var token in tokens)
            token.IsRevoked = true;
        await DisconnectTelegramAsync(userId);

        await _db.SaveChangesAsync();

        _logger.LogInformation("User {UserId} changed password, {Count} refresh tokens revoked",
            user.Id, tokens.Count);

        return await ToAuthResponse(user);
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request)
    {
        // Silent like an unknown e-mail: the last letter is still valid
        if (!_attempts.TryAdd("mail", request.Email, 3, TimeSpan.FromMinutes(15))) return;

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == request.Email);

        // Always return success to prevent email enumeration
        if (user is null)
        {
            _logger.LogWarning("Password reset requested for an unknown email");
            return;
        }

        // Invalidate previous reset tokens
        var oldTokens = await _db.PasswordResetTokens
            .Where(t => t.UserId == user.Id && !t.IsUsed)
            .ToListAsync();
        foreach (var t in oldTokens)
            t.IsUsed = true;

        var token = GenerateSecureToken();
        var resetToken = new PasswordResetToken
        {
            Token = TokenHash.Of(token),
            ExpiresAt = DateTime.UtcNow.AddHours(1),
            CreatedAt = DateTime.UtcNow,
            UserId = user.Id
        };

        _db.PasswordResetTokens.Add(resetToken);
        await _db.SaveChangesAsync();

        // In the background: a mail failure or delay in the response would reveal that the account exists
        var (email, fullName) = (user.Email!, user.FullName);
        _ = _background.Run("password reset email", sp => sp.GetRequiredService<IEmailService>()
            .SendPasswordResetEmailAsync(email, fullName, token));

        _logger.LogInformation("Password reset token created for user {UserId}", user.Id);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request)
    {
        var hash = TokenHash.Of(request.Token);
        var resetToken = await _db.PasswordResetTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.Token == hash);

        if (resetToken is null || !resetToken.IsValid)
            throw new ArgumentException("Невалідний або протермінований токен відновлення");

        resetToken.IsUsed = true;
        resetToken.User.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        resetToken.User.UpdatedAt = DateTime.UtcNow;

        // Revoke all refresh tokens
        var refreshTokens = await _db.RefreshTokens
            .Where(rt => rt.UserId == resetToken.UserId && !rt.IsRevoked)
            .ToListAsync();
        foreach (var rt in refreshTokens)
            rt.IsRevoked = true;
        if (resetToken.KeepsTelegram) resetToken.User.IsEmailVerified = true; // the letter reached its owner
        else await DisconnectTelegramAsync(resetToken.UserId);

        await _db.SaveChangesAsync();
        if (resetToken.KeepsTelegram) CheckTasks(resetToken.UserId, new() { IsEmailVerified = true });

        _logger.LogInformation("Password reset completed for user {UserId}, {Count} refresh tokens revoked",
            resetToken.UserId, refreshTokens.Count);
    }

    private void CheckTasks(long userId, TaskTrigger trigger) =>
        _ = _background.Run("task check", sp => sp.GetRequiredService<ITaskService>().CheckAndAwardAsync(userId, trigger));

    private async Task<AuthResponse> ToAuthResponse(User user, string? family = null)
    {
        var refreshToken = await CreateRefreshToken(user.Id, family);

        return new AuthResponse
        {
            Id = user.Id,
            Email = user.Email ?? string.Empty,
            IsEmailVerified = user.IsEmailVerified,
            FullName = user.FullName,
            Phone = user.Phone,
            HasPassword = user.PasswordHash is not null,
            Token = GenerateJwtToken(user),
            RefreshToken = refreshToken
        };
    }

    private async Task<string> CreateRefreshToken(long userId, string? family)
    {
        var secret = GenerateSecureToken();
        var refreshToken = new RefreshToken
        {
            Token = TokenHash.Of(secret),
            Family = family ?? Guid.NewGuid().ToString("N"),
            ExpiresAt = DateTime.UtcNow.AddDays(_jwt.RefreshTokenExpirationInDays),
            CreatedAt = DateTime.UtcNow,
            UserId = userId
        };

        _db.RefreshTokens.Add(refreshToken);
        await _db.SaveChangesAsync();

        return secret;
    }

    public async Task<AuthResponse> GoogleLoginAsync(GoogleLoginRequest request)
    {
        var googleUser = await _google.GetAsync(request.AccessToken);
        var googleEmail = googleUser.Email.ToLowerInvariant();

        var user = await _db.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.GoogleId == googleUser.Id && !u.IsDeleted);

        if (user is null)
        {
            user = await _db.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Email!.ToLower() == googleEmail && !u.IsGuest && !u.IsDeleted);

            if (user is not null)
            {
                // Anybody could have registered this e-mail before its owner: their password and sessions must stop working
                if (!user.IsEmailVerified)
                {
                    user.PasswordHash = null;
                    foreach (var token in await _db.RefreshTokens.Where(t => t.UserId == user.Id && !t.IsRevoked).ToListAsync())
                        token.IsRevoked = true;
                    await DisconnectTelegramAsync(user.Id);
                }
                user.GoogleId = googleUser.Id;
                user.IsEmailVerified = true;
                user.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                CheckTasks(user.Id, new() { IsEmailVerified = true });
                _logger.LogInformation("Google linked to existing user {UserId}", user.Id);
            }
            else
            {
                user = new User
                {
                    Email = googleUser.Email,
                    FullName = googleUser.Name ?? googleUser.Email.Split('@')[0],
                    GoogleId = googleUser.Id,
                    IsEmailVerified = true,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                _db.Users.Add(user);
                await _db.SaveChangesAsync();
                _logger.LogInformation("New user created via Google: {UserId}", user.Id);

                var authResponse = await ToAuthResponse(user);

                var capturedId = user.Id;
                var capturedEmail = user.Email!;
                var capturedFullName = user.FullName;

                ClaimOrdersByEmail(capturedId);

                var notifContext = new Dictionary<string, string>
                {
                    ["fullName"] = capturedFullName,
                    ["email"] = capturedEmail,
                    ["phone"] = "",
                    ["registrationDate"] = DateTime.UtcNow.ToString("dd.MM.yyyy HH:mm"),
                };
                _ = _background.Run("new user notification", sp => sp.GetRequiredService<INotificationService>()
            .OnNewUserAsync(capturedId, notifContext));
                CheckTasks(capturedId, new() { IsRegistration = true, IsProfileUpdated = true, IsEmailVerified = true });

                return authResponse;
            }
        }

        ClaimOrdersByEmail(user.Id);
        return await ToAuthResponse(user);
    }

    private static string GenerateSecureToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        return Convert.ToBase64String(bytes);
    }

    private string GenerateJwtToken(User user)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.Key));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email ?? string.Empty),
            new Claim(ClaimTypes.Name, user.FullName)
        };

        var token = new JwtSecurityToken(
            issuer: _jwt.Issuer,
            audience: _jwt.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_jwt.ExpirationInMinutes),
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
