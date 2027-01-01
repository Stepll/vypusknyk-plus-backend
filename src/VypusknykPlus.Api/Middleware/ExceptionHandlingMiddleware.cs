using System.Net;
using System.Text.Json;
using VypusknykPlus.Application.Services;
using VypusknykPlus.Application.Services.Ads;

namespace VypusknykPlus.Api.Middleware;

public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;
    private readonly IHostEnvironment _env;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger, IHostEnvironment env)
    {
        _next = next;
        _logger = logger;
        _env = env;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            var status = StatusOf(ex);
            // The monitor counts errors in the log, so a wrong password or an ended session must not be one
            if ((int)status < 500) _logger.LogWarning("Refused with {Status}: {Reason}", (int)status, ex.Message);
            else _logger.LogError(ex, "Unhandled exception occurred");
            await HandleExceptionAsync(context, ex, status);
        }
    }

    private static HttpStatusCode StatusOf(Exception exception) => exception switch
    {
        BadHttpRequestException bad => (HttpStatusCode)bad.StatusCode,
        ArgumentException => HttpStatusCode.BadRequest,
        KeyNotFoundException => HttpStatusCode.NotFound,
        TooManyRequestsException => HttpStatusCode.TooManyRequests,
        ForbiddenException => HttpStatusCode.Forbidden,
        NovaPoshtaException or GoogleAdsException => HttpStatusCode.ServiceUnavailable,
        UnauthorizedAccessException => HttpStatusCode.Unauthorized,
        _ => HttpStatusCode.InternalServerError
    };

    private Task HandleExceptionAsync(HttpContext context, Exception exception, HttpStatusCode statusCode)
    {
        var response = new
        {
            status = (int)statusCode,
            // 4xx messages are written by us for the user; 5xx details stay hidden in production
            message = statusCode == HttpStatusCode.RequestEntityTooLarge ? "Забагато даних. Зменште фото або список" : _env.IsDevelopment() || statusCode != HttpStatusCode.InternalServerError ? exception.Message : "An unexpected error occurred.",
            stackTrace = _env.IsDevelopment() ? exception.StackTrace : null
        };

        context.Response.ContentType = "application/json";
        context.Response.StatusCode = (int)statusCode;

        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        return context.Response.WriteAsync(JsonSerializer.Serialize(response, options));
    }
}
