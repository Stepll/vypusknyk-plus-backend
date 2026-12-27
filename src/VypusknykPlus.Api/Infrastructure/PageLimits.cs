using Microsoft.AspNetCore.Mvc.Filters;

namespace VypusknykPlus.Api.Infrastructure;

/// <summary>No list gives out more than 200 rows at once, whatever the address asks for.</summary>
public class PageLimits : IActionFilter
{
    public const int Max = 200;
    private const int MaxPage = 1_000_000;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        foreach (var name in new[] { "pageSize", "limit" })
            if (context.ActionArguments.TryGetValue(name, out var size) && size is int n) context.ActionArguments[name] = Math.Clamp(n, 1, Max);
        // Filters gathered in one object
        foreach (var query in context.ActionArguments.Values)
        {
            ClampProperty(query, "PageSize", Max);
            ClampProperty(query, "Page", MaxPage);
        }
        if (context.ActionArguments.TryGetValue("page", out var page) && page is int p) context.ActionArguments["page"] = Math.Clamp(p, 1, MaxPage);
    }

    private static void ClampProperty(object? query, string name, int max)
    {
        if (query?.GetType().GetProperty(name) is { CanWrite: true } property && property.GetValue(query) is int asked)
            property.SetValue(query, Math.Clamp(asked, 1, max));
    }

    public void OnActionExecuted(ActionExecutedContext context) { }
}
