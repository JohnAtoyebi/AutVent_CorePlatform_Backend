using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Api.Services.Edu;
using AutVent.CorePlatform.Infrastructure.Persistence;

namespace AutVent.CorePlatform.Api.Infrastructure.Email;

/// <summary>Collects emails instead of sending them.</summary>
public sealed class CapturingEmailQueue : IOrgEmailQueue
{
    /// <summary>Nothing is really sent.</summary>
    public int InProgress(string kind) => 0;

    public List<EmailMessage> Messages { get; } = [];
    public void Enqueue(EmailMessage message) => Messages.Add(message);
}

/// <summary>What a dry run's work gets: the same services the schedulers use, wired to capture email.</summary>
public sealed class DryRunContext(IServiceProvider services, CapturingEmailQueue queue)
{
    public IServiceProvider Services { get; } = services;
    public IUnitOfWork Db { get; } = services.GetRequiredService<IUnitOfWork>();

    /// <summary>The real organization email code, with its emails captured.</summary>
    public IOrgEmailService OrgEmails { get; } = ActivatorUtilities.CreateInstance<OrgEmailService>(services, (IOrgEmailQueue)queue);

    private EduService? _edu;
    /// <summary>The real Edu email code, with its emails captured.</summary>
    public EduService Edu => _edu ??= ActivatorUtilities.CreateInstance<EduService>(services, (IOrgEmailQueue)queue);

    public void Add(EmailMessage message) => queue.Enqueue(message);
}

/// <summary>
/// Runs the real email code to see exactly who an email would go to and what it would say, without sending
/// anything or changing anything: every database write happens inside a transaction that is rolled back,
/// and the emails are captured instead of queued.
/// </summary>
public sealed class EmailDryRun(IServiceScopeFactory scopeFactory)
{
    public async Task<List<EmailMessage>> RunAsync(Func<DryRunContext, Task> work, CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CorePlatformDbContext>();
        var queue = new CapturingEmailQueue();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await work(new DryRunContext(scope.ServiceProvider, queue));
        }
        finally
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        return queue.Messages;
    }
}
