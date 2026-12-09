namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>Every 15 minutes, sends any parents' weekly summaries that are due (Monday from 8am WAT).</summary>
public sealed class EduEmailScheduler(IServiceScopeFactory scopeFactory, ILogger<EduEmailScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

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
                // Batches of 200; keep going while a batch was full of sends.
                while (await edu.SendWeeklySummariesAsync(DateTime.UtcNow, stoppingToken) >= 200) { }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Edu weekly summary run failed.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
