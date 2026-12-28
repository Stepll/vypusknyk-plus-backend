using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Mcp;

/// <summary>
/// Signs in the AI assistant of an admin by the personal token. Claude and ChatGPT can only be given an address,
/// so the token is the last part of it; "Authorization: Bearer" works too. The scheme is used by /mcp/admin alone:
/// the same token opens nothing in the ordinary API.
/// </summary>
public class AdminMcpAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IAdminMcpTokenService tokens)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Scheme = "AdminMcp", Path = "/mcp/admin";
    private const string Bearer = "Bearer ";
    private static readonly object TokenKey = new(), AccessKey = new();

    /// <summary>Takes the token out of the address before anything can write the address to the log.</summary>
    public static Task HideToken(HttpContext context, RequestDelegate next)
    {
        if (context.Request.Path.StartsWithSegments(Path, out var rest) && rest.HasValue)
        {
            context.Items[TokenKey] = rest.Value!.Trim('/');
            context.Request.Path = Path;
        }
        return next(context);
    }

    public static AdminAccess? AccessOf(HttpContext context) => context.Items[AccessKey] as AdminAccess;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        var token = Context.Items[TokenKey] as string
            ?? (header.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase) ? header[Bearer.Length..].Trim() : null);
        if (await tokens.FindAsync(token) is not var (access, name)) return AuthenticateResult.Fail("Unknown token");

        Context.Items[AccessKey] = access;
        // The history of changes shows that it was done through an assistant
        var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, access.AdminId.ToString()), new(ClaimTypes.Name, $"{name} (через AI)")], Scheme);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme));
    }
}
