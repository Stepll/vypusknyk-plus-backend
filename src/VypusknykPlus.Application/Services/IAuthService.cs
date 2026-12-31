using VypusknykPlus.Application.DTOs.Auth;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public interface IAuthService
{
    Task<AuthResponse> LoginAsync(LoginRequest request);
    Task<AuthResponse> RegisterAsync(RegisterRequest request);
    Task<AuthResponse> RefreshTokenAsync(RefreshTokenRequest request);
    Task<AuthResponse> UpdateProfileAsync(long userId, UpdateProfileRequest request);
    /// <summary>Ends all sessions and returns a new one for the device where the password was changed.</summary>
    Task<AuthResponse> ChangePasswordAsync(long userId, ChangePasswordRequest request);
    Task ForgotPasswordAsync(ForgotPasswordRequest request);
    Task ResetPasswordAsync(ResetPasswordRequest request);
    Task VerifyEmailAsync(string token);
    Task ResendActivationEmailAsync(long userId);
    /// <summary>A new account for a person in the Telegram bot. The guest made for their chat becomes this account.</summary>
    Task<User> RegisterFromTelegramAsync(User? guest, string? fullName, string? phone, bool phoneVerified, string? email);
    Task<AuthResponse> GoogleLoginAsync(GoogleLoginRequest request);
}
