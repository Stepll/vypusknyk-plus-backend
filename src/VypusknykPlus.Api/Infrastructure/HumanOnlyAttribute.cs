using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Infrastructure;

/// <summary>
/// The endpoint needs a Turnstile token in the X-Human-Check header. A signed-in buyer passes without it.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public class HumanOnlyAttribute : Attribute, IAsyncActionFilter
{
    public const string Header = "X-Human-Check";
    public const string Text = "Не вдалося перевірити, що ви не робот. Оновіть сторінку й спробуйте ще раз";

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var check = http.RequestServices.GetRequiredService<IHumanCheck>();
        if (check.IsOn && http.User.Identity?.IsAuthenticated != true)
        {
            var token = http.Request.Headers[Header].ToString();
            if (token.Length == 0 && http.Request.Headers.Authorization.Count > 0)
            {
                // The session has just expired: the shop renews it on 401 and repeats the request
                context.Result = new UnauthorizedResult();
                return;
            }
            // Cloudflare tokens are up to 2048 characters
            if (token.Length is 0 or > 2048 || !await check.PassedAsync(token, RateLimits.Readable(http.Connection.RemoteIpAddress), http.RequestAborted))
            {
                context.Result = new BadRequestObjectResult(new { status = 400, message = Text });
                return;
            }
        }
        await next();
    }
}
