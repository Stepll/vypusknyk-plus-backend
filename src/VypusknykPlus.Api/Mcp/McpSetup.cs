using System.Diagnostics;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Assistant;

namespace VypusknykPlus.Api.Mcp;

public static class McpSetup
{
    public static void AddShopMcp(this IServiceCollection services)
    {
        services.AddScoped<ShopAssistant>();
        services.AddScoped<AdminAssistant>();
        services.AddScoped<ProductAssistant>();

        // The library's own log is off in appsettings.json: it calls a mistyped tool name an error, and the monitor counts errors.
        // Real failures are logged below
        services.AddMcpServer()
            .WithHttpTransport(o =>
            {
                o.Stateless = true;
                // In the stateless mode this runs for every request, so a call can't reach a tool that is not in its list
                o.ConfigureSessionOptions = (http, server, _) =>
                {
                    var isAdmin = http.Request.Path.StartsWithSegments(AdminMcpAuth.Path);
                    server.ServerInfo = isAdmin
                        ? new Implementation { Name = "vypusknyk-plus-admin", Title = "Випускник+ Адмінка", Version = "1.0.0" }
                        : new Implementation { Name = "vypusknyk-plus", Title = "Випускник+", Version = "1.0.0" };
                    server.ServerInstructions = isAdmin ? AdminTools.Instructions : ShopTools.Instructions;
                    server.ToolCollection = [.. isAdmin ? AdminToolsFor(AdminMcpAuth.AccessOf(http)) : Shop];
                    return Task.CompletedTask;
                };
            })
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, ct) =>
            {
                // Only the name and the result go to the log: arguments hold names, phones and addresses
                var log = context.Services!.GetRequiredService<ILoggerFactory>().CreateLogger("Mcp");
                var (tool, clock) = (context.MatchedPrimitive?.Id ?? "unknown", Stopwatch.StartNew());
                var metrics = context.Services!.GetRequiredService<IMetricsService>();
                void Count(bool done) => metrics.Count(Metric.Tool(Admin.Any(t => t.Tool.ProtocolTool.Name == tool), tool, done));
                try
                {
                    var result = await next(context, ct);
                    log.LogInformation("Tool {Tool} {Result} in {Elapsed} ms", tool, result.IsError == true ? "refused" : "done", clock.ElapsedMilliseconds);
                    Count(result.IsError != true);
                    return result;
                }
                catch (Exception ex) when (Explain(ex) is { } message)
                {
                    log.LogInformation("Tool {Tool} refused in {Elapsed} ms: {Kind}", tool, clock.ElapsedMilliseconds, ex.GetType().Name);
                    Count(false);
                    return Error(message);
                }
                catch (Exception ex) when (ex is not (McpException or OperationCanceledException))
                {
                    log.LogError(ex, "Tool {Tool} failed", tool);
                    Count(false);
                    return Error("Сталася помилка на сервері магазину. Спробуйте ще раз за кілька хвилин");
                }
            }));
    }

    public static void MapShopMcp(this IEndpointRouteBuilder app)
    {
        app.MapMcp("/mcp").RequireRateLimiting(RateLimits.Assistant);
        app.MapMcp(AdminMcpAuth.Path + "/{token?}").RequireRateLimiting(RateLimits.Assistant)
            .RequireAuthorization(p => p.AddAuthenticationSchemes(AdminMcpAuth.Scheme).RequireAuthenticatedUser());
    }

    private static readonly JsonSerializerOptions Json = new(McpJsonUtilities.DefaultOptions)
    {
        // Ukrainian letters as they are: escaped ones cost the assistant several times more
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly List<McpServerTool> Shop = ToolsOf<ShopTools>().Select(t => t.Tool).ToList();
    private static readonly List<(McpServerTool Tool, MethodInfo Method)> Admin = ToolsOf<AdminTools>();

    public static IEnumerable<McpServerTool> AdminToolsFor(AdminAccess? access) => access is null ? [] : Admin
        .Where(t => AdminPageFilter.IsAllowed(access, t.Method.GetCustomAttribute<AdminPageAttribute>(),
            isRead: t.Method.GetCustomAttribute<McpServerToolAttribute>()!.ReadOnly, isSelf: false))
        .Select(t => t.Tool);

    private static List<(McpServerTool Tool, MethodInfo Method)> ToolsOf<T>() where T : class => typeof(T).GetMethods()
        .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)
        .Select(m => (McpServerTool.Create(m, context => ActivatorUtilities.CreateInstance<T>(context.Services!), new() { SerializerOptions = Json }), m)).ToList();

    private static CallToolResult Error(string message) => new() { IsError = true, Content = [new TextContentBlock { Text = message }] };

    /// <summary>The same exceptions as in ExceptionHandlingMiddleware: their messages are written for the user.</summary>
    private static string? Explain(Exception ex) => ex switch
    {
        JsonException json => $"Некоректні параметри{(json.Path is { Length: > 1 } path ? $" у {path}" : "")}. Перевірте назви полів і типи за описом інструмента",
        ArgumentException { InnerException: JsonException inner } => Explain(inner),
        ArgumentException or KeyNotFoundException or TooManyRequestsException or ForbiddenException => ex.Message,
        NovaPoshtaException => ex.Message + ". Відділення можна вказати словами: місто і номер",
        _ => null,
    };
}
