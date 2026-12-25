using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace VypusknykPlus.Application.Services;

public interface IBackgroundTaskRunner
{
    /// <summary>
    /// Runs work after the request without blocking it. The work gets its own DI scope,
    /// so it never shares a DbContext with the request, and failures are always logged.
    /// </summary>
    Task Run(string name, Func<IServiceProvider, Task> work);
}

public class BackgroundTaskRunner(IServiceScopeFactory scopeFactory, ILogger<BackgroundTaskRunner> logger) : IBackgroundTaskRunner
{
    public Task Run(string name, Func<IServiceProvider, Task> work)
    {
        // The request's HttpContext must not leak into work that outlives the request
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(async () =>
            {
                try
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    await work(scope.ServiceProvider);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Background task {TaskName} failed", name);
                }
            });
        }
    }
}
