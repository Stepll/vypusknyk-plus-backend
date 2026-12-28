using System.Diagnostics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Assistant;

namespace VypusknykPlus.Api.Mcp;

public static class McpSetup
{
    public static void AddShopMcp(this IServiceCollection services)
    {
        services.AddScoped<ShopAssistant>();
        // Ukrainian letters as they are: escaped ones cost the assistant several times more
        var json = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        // The library's own log is off in appsettings.json: it calls a mistyped tool name an error, and the monitor counts errors.
        // Real failures are logged below
        services.AddMcpServer(o =>
            {
                o.ServerInfo = new Implementation { Name = "vypusknyk-plus", Title = "Випускник+", Version = "1.0.0" };
                o.ServerInstructions = ShopTools.Instructions;
            })
            .WithHttpTransport(o => o.Stateless = true)
            .WithTools<ShopTools>(json)
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (context, ct) =>
            {
                // Only the name and the result go to the log: arguments hold names, phones and addresses
                var log = context.Services!.GetRequiredService<ILoggerFactory>().CreateLogger("Mcp");
                var (tool, clock) = (context.MatchedPrimitive?.Id ?? "unknown", Stopwatch.StartNew());
                try
                {
                    var result = await next(context, ct);
                    log.LogInformation("Tool {Tool} {Result} in {Elapsed} ms", tool, result.IsError == true ? "refused" : "done", clock.ElapsedMilliseconds);
                    return result;
                }
                catch (Exception ex) when (Explain(ex) is { } message)
                {
                    log.LogInformation("Tool {Tool} refused in {Elapsed} ms: {Kind}", tool, clock.ElapsedMilliseconds, ex.GetType().Name);
                    return Error(message);
                }
                catch (Exception ex) when (ex is not (McpException or OperationCanceledException))
                {
                    log.LogError(ex, "Tool {Tool} failed", tool);
                    return Error("Сталася помилка на сервері магазину. Спробуйте ще раз за кілька хвилин");
                }
            }));
    }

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
