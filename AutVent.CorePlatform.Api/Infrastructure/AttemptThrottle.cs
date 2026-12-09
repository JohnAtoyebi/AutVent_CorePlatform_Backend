using Microsoft.Extensions.Caching.Memory;

namespace AutVent.CorePlatform.Api.Infrastructure;

/// <summary>
/// Limits tries against one account, whatever address they come from. The address limits alone can't:
/// a school or a mobile network puts hundreds of real people behind one address, so those have to be generous.
/// Counts are kept in memory, per API instance.
/// </summary>
public sealed class AttemptThrottle : IDisposable
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    private const int PasswordsPerAddress = 10;
    private const int PasswordsPerAccount = 50;
    private const int ResetLinksPerAccount = 5;

    private readonly MemoryCache _counts = new(new MemoryCacheOptions());
    private readonly Lock _gate = new();

    /// <summary>
    /// Counts a password try before checking it, so a burst sent at once can't slip through. One address gets few
    /// tries per account; the higher overall cap stops many addresses working together, without letting
    /// one stranger lock the real owner out.
    /// </summary>
    public bool TryPassword(string email, string address) =>
        Take(($"pw:{email}|{address}", PasswordsPerAddress), ($"pw:{email}", PasswordsPerAccount));

    /// <summary>The password was right: that try doesn't count.</summary>
    public void PasswordAccepted(string email, string address)
    {
        lock (_gate)
        {
            _counts.Remove($"pw:{email}|{address}");
            if (_counts.TryGetValue($"pw:{email}", out Counter? all) && all!.Value > 0) all.Value--;
        }
    }

    /// <summary>The password was reset from an emailed link: earlier wrong tries no longer matter.</summary>
    public void PasswordReset(string email, string address)
    {
        lock (_gate)
        {
            _counts.Remove($"pw:{email}|{address}");
            _counts.Remove($"pw:{email}");
        }
    }

    public bool TryResetLink(string email) => Take(($"reset:{email}", ResetLinksPerAccount));

    private bool Take(params (string Key, int Limit)[] limits)
    {
        lock (_gate)
        {
            var counters = limits.Select(l => (l.Limit, Counter: _counts.GetOrCreate(l.Key, entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = Window;
                return new Counter();
            })!)).ToList();
            if (counters.Any(c => c.Counter.Value >= c.Limit)) return false;
            foreach (var c in counters) c.Counter.Value++;
            return true;
        }
    }

    public void Dispose() => _counts.Dispose();

    private sealed class Counter { public int Value; }
}
