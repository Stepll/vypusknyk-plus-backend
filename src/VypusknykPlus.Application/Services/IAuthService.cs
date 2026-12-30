using VypusknykPlus.Application.DTOs.Auth;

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
    Task<AuthResponse> GoogleLoginAsync(GoogleLoginRequest request);
}
