using System.Collections.Concurrent;
using System.Threading.Channels;
using AutVent.CorePlatform.Api.Common.Email;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

/// <summary>
/// Organization emails (welcome, receipts, reminders, announcements) are queued
/// rather than sent inside the request, so adding a member or posting to 300
/// members never makes the page wait on the email provider.
/// </summary>
public interface IOrgEmailQueue
{
    void Enqueue(EmailMessage message);

    /// <summary>Emails of this kind that are waiting or being sent right now.</summary>
    int InProgress(string kind);
}

public sealed class OrgEmailQueue : IOrgEmailQueue
{
    private readonly Channel<EmailMessage> _channel = Channel.CreateUnbounded<EmailMessage>(
        new UnboundedChannelOptions { SingleReader = true });

    public ChannelReader<EmailMessage> Reader => _channel.Reader;

    private readonly ConcurrentDictionary<string, int> _inProgress = new();

    public void Enqueue(EmailMessage message)
    {
        _inProgress.AddOrUpdate(message.Kind ?? "", 1, (_, n) => n + 1);
        _channel.Writer.TryWrite(message);
    }

    public int InProgress(string kind) => _inProgress.GetValueOrDefault(kind);

    /// <summary>The dispatcher is finished with it, whether it went or failed.</summary>
    public void Done(EmailMessage message) => _inProgress.AddOrUpdate(message.Kind ?? "", 0, (_, n) => Math.Max(0, n - 1));

    /// <summary>Emails waiting to be handed to the provider.</summary>
    public int Pending => _channel.Reader.CanCount ? _channel.Reader.Count : 0;
}

/// <summary>Sends queued organization emails one at a time, paced under Resend's rate limit.</summary>
public sealed class OrgEmailDispatcher(
    OrgEmailQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<OrgEmailDispatcher> logger) : BackgroundService
{
    // Resend allows about 2 requests a second per account.
    private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(600);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var provider = scope.ServiceProvider.GetRequiredService<IEmailProvider>();
                await provider.SendAsync(message, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Organization email to {To} failed.", message.To);
            }
            finally
            {
                queue.Done(message);
            }

            await Task.Delay(Pace, stoppingToken);
        }
    }
}
