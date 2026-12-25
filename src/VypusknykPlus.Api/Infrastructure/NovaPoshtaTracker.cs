using VypusknykPlus.Application.Services;

namespace VypusknykPlus.Api.Infrastructure;

/// <summary>Updates parcel statuses every half an hour.</summary>
public class NovaPoshtaTracker(IServiceScopeFactory scopes, ILogger<NovaPoshtaTracker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IWaybillService>().RefreshAllAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Parcel tracking failed, will retry in 30 minutes");
            }
        }
    }
}
