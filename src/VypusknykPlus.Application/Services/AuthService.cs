using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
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
    private readonly AppDbContext _db;
    private readonly JwtSettings _jwt;
    private readonly IBackgroundTaskRunner _background;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AuthService> _logger;

    public AuthService(AppDbContext db, IOptions<JwtSettings> jwt, IBackgroundTaskRunner background, IServiceScopeFactory scopeFactory, ILogger<AuthService> logger)
    {
        _db = db;
        _jwt = jwt.Value;
        _background = background;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == request.Email && !u.IsGuest);

        if (user is null || user.PasswordHash is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            throw new UnauthorizedAccessException("Невірний email або пароль");

        _logger.LogInformation("User {Email} logged in", user.Email);

        var loginEmail = user.Email!;
        var loginId = user.Id;
        _ = _background.Run("claim guest orders", sp => sp.GetRequiredService<IOrderService>()
            .ClaimGuestOrdersAsync(loginId, loginEmail, null));

        return await ToAuthResponse(user);
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request)
    {
        if (await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == request.Email && !u.IsGuest))
            throw new ArgumentException("Користувач з таким email вже існує");

        var phone = PhoneNumber.Normalize(request.Phone);
        var guestUser = phone is not null
            ? await _db.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Phone == phone && u.IsGuest && !u.IsDeleted)
            : null;
        if (guestUser is null) await EnsurePhoneIsFreeAsync(phone, null);

        User user;
        if (guestUser is not null)
        {
            guestUser.IsGuest = false;
            guestUser.Email = request.Email;
            guestUser.FullName = request.FullName;
            guestUser.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);
            guestUser.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            user = guestUser;
            _logger.LogInformation("Guest user {Phone} converted to registered user {Email}", phone, user.Email);
        }
        else
        {
            user = new User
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
            _logger.LogInformation("New user registered: {Email}", user.Email);
        }

        var capturedId = user.Id;
        var capturedEmail = user.Email!;
        var capturedFullName = user.FullName;

        _ = _background.Run("claim guest orders", sp => sp.GetRequiredService<IOrderService>()
            .ClaimGuestOrdersAsync(capturedId, capturedEmail, null));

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

        _ = _background.Run("task check", sp => sp.GetRequiredService<ITaskService>()
            .CheckAndAwardAsync(capturedId, new TaskTrigger { IsRegistration = true, IsProfileUpdated = true }));

        return await ToAuthResponse(user);
    }

    // The phone is unique in the database, guests and deleted users included
    private async Task EnsurePhoneIsFreeAsync(string? phone, long? exceptUserId)
    {
        if (phone is not null && await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Phone == phone && u.Id != exceptUserId))
            throw new ArgumentException("Цей номер телефону вже використовується. Вкажіть інший або зверніться до нас");
    }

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

        var token = new EmailVerificationToken
        {
            Token = GenerateSecureToken(),
            ExpiresAt = DateTime.UtcNow.AddHours(24),
            CreatedAt = DateTime.UtcNow,
            UserId = userId
        };

        db.EmailVerificationTokens.Add(token);
        await db.SaveChangesAsync();

        await emailService.SendActivationEmailAsync(email, fullName, token.Token);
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
        await SendActivationEmailInNewScopeAsync(user.Id, user.Email, user.FullName);
    }

    public async Task VerifyEmailAsync(string token)
    {
        var verToken = await _db.EmailVerificationTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.Token == token);

        if (verToken is null || !verToken.IsValid)
            throw new ArgumentException("Невалідне або протерміноване посилання підтвердження");

        verToken.IsUsed = true;
        verToken.User.IsEmailVerified = true;
        verToken.User.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        var verifiedUserId = verToken.User.Id;
        _ = _background.Run("task check", sp => sp.GetRequiredService<ITaskService>()
            .CheckAndAwardAsync(verifiedUserId, new TaskTrigger { IsEmailVerified = true }));

        _logger.LogInformation("Email verified for user {Email}", verToken.User.Email);
    }

    public async Task<AuthResponse> RefreshTokenAsync(RefreshTokenRequest request)
    {
        var storedToken = await _db.RefreshTokens
            .Include(rt => rt.User)
            .FirstOrDefaultAsync(rt => rt.Token == request.RefreshToken);

        if (storedToken is null)
            throw new UnauthorizedAccessException("Невалідний refresh token");

        if (storedToken.IsRevoked)
        {
            _logger.LogWarning("Attempt to use revoked refresh token for user {UserId}", storedToken.UserId);
            throw new UnauthorizedAccessException("Refresh token відкликано");
        }

        if (storedToken.IsExpired)
            throw new UnauthorizedAccessException("Refresh token протермінований");

        // Revoke old token
        storedToken.IsRevoked = true;

        // Generate new tokens (rotation)
        var response = await ToAuthResponse(storedToken.User);

        _logger.LogInformation("Refresh token rotated for user {Email}", storedToken.User.Email);

        return response;
    }

    public async Task<AuthResponse> UpdateProfileAsync(long userId, UpdateProfileRequest request)
    {
        var user = await _db.Users.FindAsync(userId)
            ?? throw new KeyNotFoundException("Користувача не знайдено");

        var phone = PhoneNumber.Normalize(request.Phone);
        if (phone != user.Phone) await EnsurePhoneIsFreeAsync(phone, userId);

        user.FullName = request.FullName;
        user.Phone = phone;
        user.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();

        _ = _background.Run("task check", sp => sp.GetRequiredService<ITaskService>()
            .CheckAndAwardAsync(userId, new TaskTrigger { IsProfileUpdated = true }));

        return await ToAuthResponse(user);
    }

    public async Task ChangePasswordAsync(long userId, ChangePasswordRequest request)
    {
        var user = await _db.Users.FindAsync(userId)
            ?? throw new KeyNotFoundException("Користувача не знайдено");

        if (user.PasswordHash is null || !BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
            throw new UnauthorizedAccessException("Невірний поточний пароль");

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;

        // Revoke all refresh tokens on password change
        var tokens = await _db.RefreshTokens
            .Where(rt => rt.UserId == userId && !rt.IsRevoked)
            .ToListAsync();

        foreach (var token in tokens)
            token.IsRevoked = true;

        await _db.SaveChangesAsync();

        _logger.LogInformation("User {Email} changed password, {Count} refresh tokens revoked",
            user.Email, tokens.Count);
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == request.Email);

        // Always return success to prevent email enumeration
        if (user is null)
        {
            _logger.LogWarning("Password reset requested for non-existent email {Email}", request.Email);
            return;
        }

        // Invalidate previous reset tokens
        var oldTokens = await _db.PasswordResetTokens
            .Where(t => t.UserId == user.Id && !t.IsUsed)
            .ToListAsync();
        foreach (var t in oldTokens)
            t.IsUsed = true;

        var resetToken = new PasswordResetToken
        {
            
            Token = GenerateSecureToken(),
            ExpiresAt = DateTime.UtcNow.AddHours(1),
            CreatedAt = DateTime.UtcNow,
            UserId = user.Id
        };

        _db.PasswordResetTokens.Add(resetToken);
        await _db.SaveChangesAsync();

        // In the background: a mail failure or delay in the response would reveal that the account exists
        var (email, fullName, token) = (user.Email!, user.FullName, resetToken.Token);
        _ = _background.Run("password reset email", sp => sp.GetRequiredService<IEmailService>()
            .SendPasswordResetEmailAsync(email, fullName, token));

        _logger.LogInformation("Password reset token created for user {Email}", user.Email);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request)
    {
        var resetToken = await _db.PasswordResetTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.Token == request.Token);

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

        await _db.SaveChangesAsync();

        _logger.LogInformation("Password reset completed for user {Email}, {Count} refresh tokens revoked",
            resetToken.User.Email, refreshTokens.Count);
    }

    private async Task<AuthResponse> ToAuthResponse(User user)
    {
        var refreshToken = await CreateRefreshToken(user.Id);

        return new AuthResponse
        {
            Id = user.Id,
            Email = user.Email ?? string.Empty,
            IsEmailVerified = user.IsEmailVerified,
            FullName = user.FullName,
            Phone = user.Phone,
            Token = GenerateJwtToken(user),
            RefreshToken = refreshToken.Token
        };
    }

    private async Task<RefreshToken> CreateRefreshToken(long userId)
    {
        var refreshToken = new RefreshToken
        {
            
            Token = GenerateSecureToken(),
            ExpiresAt = DateTime.UtcNow.AddDays(_jwt.RefreshTokenExpirationInDays),
            CreatedAt = DateTime.UtcNow,
            UserId = userId
        };

        _db.RefreshTokens.Add(refreshToken);
        await _db.SaveChangesAsync();

        return refreshToken;
    }

    public async Task<AuthResponse> GoogleLoginAsync(GoogleLoginRequest request)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", request.AccessToken);

        var googleUser = await http.GetFromJsonAsync<GoogleUserInfo>("https://www.googleapis.com/oauth2/v3/userinfo")
            ?? throw new UnauthorizedAccessException("Не вдалося отримати дані від Google");

        if (string.IsNullOrEmpty(googleUser.Email))
            throw new UnauthorizedAccessException("Google акаунт не має email");

        var user = await _db.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.GoogleId == googleUser.Sub && !u.IsDeleted);

        if (user is null)
        {
            user = await _db.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Email == googleUser.Email && !u.IsGuest && !u.IsDeleted);

            if (user is not null)
            {
                user.GoogleId = googleUser.Sub;
                user.IsEmailVerified = true;
                user.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();
                _logger.LogInformation("Google linked to existing user {Email}", user.Email);
            }
            else
            {
                user = new User
                {
                    Email = googleUser.Email,
                    FullName = googleUser.Name ?? googleUser.Email.Split('@')[0],
                    GoogleId = googleUser.Sub,
                    IsEmailVerified = true,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };
                _db.Users.Add(user);
                await _db.SaveChangesAsync();
                _logger.LogInformation("New user created via Google: {Email}", user.Email);

                var authResponse = await ToAuthResponse(user);

                var capturedId = user.Id;
                var capturedEmail = user.Email!;
                var capturedFullName = user.FullName;

                _ = _background.Run("claim guest orders", sp => sp.GetRequiredService<IOrderService>()
            .ClaimGuestOrdersAsync(capturedId, capturedEmail, null));

                var notifContext = new Dictionary<string, string>
                {
                    ["fullName"] = capturedFullName,
                    ["email"] = capturedEmail,
                    ["phone"] = "",
                    ["registrationDate"] = DateTime.UtcNow.ToString("dd.MM.yyyy HH:mm"),
                };
                _ = _background.Run("new user notification", sp => sp.GetRequiredService<INotificationService>()
            .OnNewUserAsync(capturedId, notifContext));

                return authResponse;
            }
        }

        return await ToAuthResponse(user);
    }

    private class GoogleUserInfo
    {
        [JsonPropertyName("sub")] public string Sub { get; set; } = string.Empty;
        [JsonPropertyName("email")] public string Email { get; set; } = string.Empty;
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("email_verified")] public bool EmailVerified { get; set; }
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
