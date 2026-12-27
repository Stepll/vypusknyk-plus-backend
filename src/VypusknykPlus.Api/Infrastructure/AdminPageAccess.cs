using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Infrastructure;

/// <summary>
/// Admin panel page (key from Role.Pages) required to use an endpoint.
/// An attribute on an action replaces the one on its controller.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class AdminPageAttribute(string page) : Attribute
{
    public string Page { get; } = page;

    /// <summary>Other pages that also need to read this data (GET only).</summary>
    public string[] ReadAlso { get; set; } = [];

    /// <summary>Reference data that every admin may read (GET only).</summary>
    public bool ReadAny { get; set; }

    /// <summary>Also allowed when route "id" is the caller's own admin id.</summary>
    public bool AllowSelf { get; set; }
}

/// <summary>Endpoint available to every admin regardless of role.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class AnyAdminAttribute : Attribute;

/// <summary>
/// Enforces role pages on every admin endpoint. An admin endpoint without
/// an attribute is available to SuperAdmin only.
/// </summary>
public class AdminPageFilter(IAdminAccessService accessService) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var metadata = context.ActionDescriptor.EndpointMetadata;
        if (!metadata.OfType<IAuthorizeData>().Any(a => a.Roles == "Admin")) return;

        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true) return; // handled by UseAuthorization

        var access = long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? await accessService.GetAsync(id)
            : null;

        if (access is null || !access.IsCurrent(user))
        {
            context.Result = new UnauthorizedObjectResult(new { status = 401, message = "Сесія закінчилась. Увійдіть знову" });
            return;
        }

        var rule = metadata.LastOrDefault(m => m is AdminPageAttribute or AnyAdminAttribute);
        var isRead = HttpMethods.IsGet(context.HttpContext.Request.Method);
        var isSelf = context.RouteData.Values["id"]?.ToString() == id.ToString();

        if (!IsAllowed(access, rule, isRead, isSelf))
            context.Result = new ObjectResult(new { status = 403, message = "Недостатньо прав для цієї дії" }) { StatusCode = 403 };
    }

    public static bool IsAllowed(AdminAccess access, object? rule, bool isRead, bool isSelf) =>
        access.IsSuperAdmin || rule switch
        {
            AnyAdminAttribute => true,
            AdminPageAttribute p => access.Can(p.Page)
                || (p.AllowSelf && isSelf)
                || (isRead && (p.ReadAny || p.ReadAlso.Any(access.Can))),
            _ => false,
        };
}
