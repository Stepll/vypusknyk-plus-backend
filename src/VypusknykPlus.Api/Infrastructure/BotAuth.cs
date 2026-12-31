using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Telegram;

namespace VypusknykPlus.Api.Infrastructure;

/// <summary>
/// Signs in the Telegram bot by the shared key; the second header says on whose behalf it calls. Both schemes are used by /api/v1/bot alone.
/// The admin scheme gives the same claims as the panel's token, so [AdminPage] and the history of changes work as usual.
/// </summary>
public class BotAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    IOptions<TelegramSettings> settings, TelegramAccounts accounts) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Bot = "Bot", BotAdmin = "BotAdmin";
    private const string KeyHeader = "X-Bot-Key", PersonHeader = "X-Telegram-Id", PersonClaim = "telegram";

    public static long PersonOf(ClaimsPrincipal user) =>
        long.TryParse(user.FindFirstValue(PersonClaim), out var id) ? id : throw new ArgumentException("Не вказано, від кого запит");

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!settings.Value.IsEnabled || !IsKey(Request.Headers[KeyHeader].ToString())) return AuthenticateResult.Fail("Unknown bot");

        var claims = new List<Claim>();
        if (long.TryParse(Request.Headers[PersonHeader], out var person)) claims.Add(new(PersonClaim, person.ToString()));
        if (Scheme.Name == BotAdmin)
        {
            if (await accounts.AdminAsync(person) is not var (access, name)) return AuthenticateResult.Fail("Not an admin");
            claims.AddRange([new(ClaimTypes.NameIdentifier, access.AdminId.ToString()), new(ClaimTypes.Name, $"{name} (через Telegram)"),
                new(ClaimTypes.Role, "Admin"), new(AdminAccess.StampClaim, access.Stamp)]);
        }
        return AuthenticateResult.Success(new(new(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Response.WriteAsJsonAsync(new { status = 401, message = "Доступ до адмінки з Telegram не діє. Підключіть його знову в адмінці" });
    }

    // Hashes have the same length, so the time of the comparison tells nothing about the key
    private bool IsKey(string given) => CryptographicOperations.FixedTimeEquals(
        SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(settings.Value.BotKey.Trim())));
}
