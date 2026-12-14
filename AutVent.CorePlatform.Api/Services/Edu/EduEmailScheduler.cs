using AutVent.CorePlatform.Api.Infrastructure;
using AutVent.CorePlatform.Infrastructure.Persistence;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// Every 5 minutes: sends broadcasts whose scheduled time has come, and any parents' weekly summaries that are
/// due (Monday from 8am WAT).
/// </summary>
public sealed class EduEmailScheduler(IServiceScopeFactory scopeFactory, ILogger<EduEmailScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the app finish starting (and migrating) first.
        await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken);
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var edu = scope.ServiceProvider.GetRequiredService<EduService>();
                var context = scope.ServiceProvider.GetRequiredService<CorePlatformDbContext>();
                // One instance at a time: due broadcasts, then weekly summaries in batches of 200, going on while a batch was full of sends.
                await SchedulerLock.TryRunAsync(context, SchedulerLock.EduEmails, async () =>
                {
                    await edu.SendDueBroadcastsAsync(DateTime.UtcNow, stoppingToken);
                    while (await edu.SendWeeklySummariesAsync(DateTime.UtcNow, stoppingToken) >= 200) { }
                }, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Edu email run failed.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
