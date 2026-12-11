using AutVent.CorePlatform.Api.Services;

namespace AutVent.CorePlatform.Api.Infrastructure;

/// <summary>
/// Every minute: lifts workspace suspensions/locks and member restrictions whose end date has passed,
/// and tells the people affected. The access checks already ignore an expired end date, so this only
/// tidies the record and sends the "it's lifted" notice.
/// </summary>
public sealed class RestrictionExpiryScheduler(
    IServiceScopeFactory scopeFactory,
    ILogger<RestrictionExpiryScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var restrictions = scope.ServiceProvider.GetRequiredService<IRestrictionService>();
                var lifted = await restrictions.LiftExpiredAsync(stoppingToken);
                if (lifted > 0)
                {
                    logger.LogInformation("Lifted {Count} expired restriction(s).", lifted);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Restriction expiry run failed.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
