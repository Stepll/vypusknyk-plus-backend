using Serilog.Events;

namespace VypusknykPlus.Api.Infrastructure;

public static class RequestLog
{
    /// <summary>The bot looks into its queue every two seconds: written down, that would hide everything else in the log. Failures stay.</summary>
    public static LogEventLevel Level(HttpContext http, double elapsed, Exception? error) =>
        error is not null || http.Response.StatusCode >= 500 ? LogEventLevel.Error
        : http.Response.StatusCode < 400 && HttpMethods.IsGet(http.Request.Method) && http.Request.Path == "/api/v1/bot/service/outbox" ? LogEventLevel.Debug
        : LogEventLevel.Information;
}
