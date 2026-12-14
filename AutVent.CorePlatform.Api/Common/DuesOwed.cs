using System.Globalization;
using AutVent.CorePlatform.Domain.Entities;

namespace AutVent.CorePlatform.Api.Common;

/// <summary>
/// What a member owes in dues (or contributions): their pending entries, oldest first.
/// Shared by the reminder email, the pay page and the payment that settles them, so all three
/// name the periods the same way and agree on what may be paid.
/// </summary>
public static class DuesOwed
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    /// <summary>The entry's own note, without anything a payment appended (" · Paid with …").</summary>
    public static string BaseNote(OrgLedgerEntry entry) =>
        string.IsNullOrWhiteSpace(entry.Notes) ? string.Empty : entry.Notes.Split(" · ")[0].Trim();

    /// <summary>The period an entry is for, e.g. "December 2026"; the due date when it has no period note.</summary>
    public static string Label(OrgLedgerEntry entry)
    {
        var note = BaseNote(entry);
        foreach (var prefix in new[] { "Dues for ", "Contribution for " })
        {
            if (note.StartsWith(prefix, StringComparison.Ordinal)) return note[prefix.Length..];
        }
        return note.Length > 0 && note.Length <= 60
            ? note
            : DateTime.SpecifyKind(entry.OccurredAtUtc, DateTimeKind.Utc).AddHours(1).ToString("d MMMM yyyy", En);
    }

    /// <summary>
    /// The least a member may pay: the oldest period in full, so every payment clears at least one.
    /// Owing a single period, that's also the most: the amount isn't editable.
    /// </summary>
    public static decimal Minimum(IReadOnlyList<OrgLedgerEntry> owedOldestFirst) =>
        owedOldestFirst.Count == 0 ? 0m : owedOldestFirst[0].Amount;

    public static decimal Total(IReadOnlyList<OrgLedgerEntry> owed) => owed.Sum(e => e.Amount);
}
