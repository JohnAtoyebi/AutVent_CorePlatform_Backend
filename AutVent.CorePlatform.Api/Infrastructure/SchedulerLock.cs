using System.Data;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Infrastructure;

/// <summary>
/// Makes a background job run on one server at a time, however many instances of the API are up.
/// It holds a Postgres advisory lock for the length of the run: another instance that ticks at the
/// same moment can't take it, so it skips that run instead of sending the same emails or billing twice.
/// The lock belongs to the database session, so it's released even if the instance dies mid-run.
/// </summary>
public static class SchedulerLock
{
    /// <summary>Organization emails, recurring dues and dues reminders (OrgEmailScheduler).</summary>
    public const long OrgEmails = 7_301_001;

    /// <summary>Edu parents' weekly summaries (EduEmailScheduler).</summary>
    public const long EduEmails = 7_301_002;

    /// <summary>Runs <paramref name="work"/> if no other instance is running the same job; returns false if one is.</summary>
    public static async Task<bool> TryRunAsync(CorePlatformDbContext db, long key, Func<Task> work, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational() || !db.Database.IsNpgsql())
        {
            await work();
            return true;
        }

        // Keep one connection open for the whole run: the lock lives on it, and the job's queries reuse it.
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (!await ScalarAsync(db, "SELECT pg_try_advisory_lock(@key)", key, cancellationToken)) return false;
            try
            {
                await work();
                return true;
            }
            finally
            {
                // Not with the job's token: the lock must go back even when the app is stopping.
                await ScalarAsync(db, "SELECT pg_advisory_unlock(@key)", key, CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task<bool> ScalarAsync(CorePlatformDbContext db, string sql, long key, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "key";
        parameter.DbType = DbType.Int64;
        parameter.Value = key;
        command.Parameters.Add(parameter);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }
}
