using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AutVent.CorePlatform.Api.Common;

/// <summary>
/// One of an organization's recurring dues (e.g. "Monthly dues", "Annual levy"): how much each active
/// member owes, and how often it falls due. An organization can have several; they're stored as a JSON
/// array on Business.DuesScheduleJson (a single object, from before there could be several, reads as one).
/// On each due date (8am WAT) the scheduler records a pending dues entry for every active member,
/// which sends them the dues reminder email (if dues reminders are switched on).
/// </summary>
public sealed class OrgDuesSchedule
{
    /// <summary>The id of the schedule an organization had before there could be several; its references have no code.</summary>
    public const string OriginalId = "main";

    /// <summary>The most schedules one organization can have.</summary>
    public const int MaxSchedules = 10;

    // No W, so a code can't be mistaken for a weekly period; no look-alikes (0/O, 1/I/L).
    private const string IdAlphabet = "ABCDEFGHJKMNPQRSTUVXYZ23456789";
    private static readonly Regex WeeklyReference = new(@"^DUES-(?:[A-Z0-9]{4}-)?W\d{4}-", RegexOptions.Compiled);

    /// <summary>Set by the server: "main", or a 4-character code that also goes in the ledger references.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>What members see, e.g. "Monthly dues" or "Annual levy".</summary>
    public string Name { get; set; } = "Dues";

    public const string Weekly = "weekly";
    public const string Monthly = "monthly";
    public const string Yearly = "yearly";

    /// <summary>Hour of the day, in WAT, when dues fall due and reminders go out.</summary>
    public const int DueHourWat = 8;

    /// <summary>Every ledger reference this schedule writes starts with this.</summary>
    public const string ReferencePrefix = "DUES-";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-GB");

    public bool Enabled { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "NGN";

    /// <summary>"weekly", "monthly" or "yearly".</summary>
    public string Frequency { get; set; } = Monthly;

    /// <summary>Weekly dues: the day they fall due, 1 = Monday ... 7 = Sunday.</summary>
    public int DayOfWeek { get; set; } = 1;

    /// <summary>Monthly and yearly dues: the day of the month, 1-28 so every month has it.</summary>
    public int DayOfMonth { get; set; } = 1;

    /// <summary>Yearly dues: the month, 1-12.</summary>
    public int Month { get; set; } = 1;

    /// <summary>
    /// Set by the server when the schedule is switched on or its timing changes (midnight WAT that day, in UTC).
    /// Due dates before it are never billed, so turning dues on never charges for periods already gone.
    /// </summary>
    public DateTime? StartedOnUtc { get; set; }

    /// <summary>
    /// Set by the scheduler while this schedule is switched on but over the plan's limit (after a
    /// downgrade), so it isn't billing. When it runs again it starts from that moment: periods that
    /// fell due while it was stopped are never billed.
    /// </summary>
    public bool StoppedByPlan { get; set; }

    /// <summary>All of an organization's schedules, in the order they were added.</summary>
    public static List<OrgDuesSchedule> ParseAll(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            var trimmed = json.TrimStart();
            if (trimmed.StartsWith('['))
            {
                return (JsonSerializer.Deserialize<List<OrgDuesSchedule>>(json, Json) ?? [])
                    .Where(s => !string.IsNullOrWhiteSpace(s.Id))
                    .ToList();
            }

            // The single schedule from before there could be several.
            var single = JsonSerializer.Deserialize<OrgDuesSchedule>(json, Json);
            if (single is null || (!single.Enabled && single.Amount <= 0)) return [];
            single.Id = OriginalId;
            single.Name = string.IsNullOrWhiteSpace(single.Name) ? "Dues" : single.Name;
            return [single];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string? ToJson(IReadOnlyList<OrgDuesSchedule> schedules) =>
        schedules.Count == 0 ? null : JsonSerializer.Serialize(schedules, Json);

    /// <summary>
    /// The schedules that actually run: switched on, in the order they were added, up to the plan's
    /// limit (null = all). After a downgrade the newest ones stop until the owner pauses others or upgrades.
    /// </summary>
    public static HashSet<string> RunningIds(IEnumerable<OrgDuesSchedule> schedules, int? maxEnabled) =>
        schedules.Where(s => s.Enabled).Take(maxEnabled ?? int.MaxValue).Select(s => s.Id).ToHashSet();

    /// <summary>A new schedule id, not already used by <paramref name="existing"/>.</summary>
    public static string NewId(IEnumerable<OrgDuesSchedule> existing)
    {
        var taken = existing.Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var id = new string(Enumerable.Range(0, 4).Select(_ => IdAlphabet[RandomNumberGenerator.GetInt32(IdAlphabet.Length)]).ToArray());
            if (!taken.Contains(id)) return id;
        }
    }

    /// <summary>Lower-cases the frequency and currency; returns an error message, or null when valid.</summary>
    public string? Normalize()
    {
        Name = (Name ?? string.Empty).Trim();
        Frequency = (Frequency ?? string.Empty).Trim().ToLowerInvariant();
        Currency = string.IsNullOrWhiteSpace(Currency) ? "NGN" : Currency.Trim().ToUpperInvariant();
        if (Name.Length == 0) return "Give these dues a name, e.g. Monthly dues.";
        if (Name.Length > 40) return "Keep the name to 40 characters.";
        if (Frequency is not (Weekly or Monthly or Yearly)) return "Choose weekly, monthly or yearly.";
        if (Enabled && Amount <= 0) return "Enter how much each member pays.";
        if (Amount < 0) return "The amount can't be negative.";
        if (DayOfWeek is < 1 or > 7) return "Choose a day of the week.";
        if (DayOfMonth is < 1 or > 28) return "Choose a day between 1 and 28.";
        if (Month is < 1 or > 12) return "Choose a month.";
        return null;
    }

    /// <summary>True when a change to this schedule changes when dues fall due.</summary>
    public bool TimingDiffersFrom(OrgDuesSchedule other) =>
        Frequency != other.Frequency
        || (Frequency == Weekly && DayOfWeek != other.DayOfWeek)
        || (Frequency != Weekly && DayOfMonth != other.DayOfMonth)
        || (Frequency == Yearly && Month != other.Month);

    /// <summary>The most recent due moment at or before <paramref name="nowUtc"/>, in UTC.</summary>
    public DateTime LatestDueUtc(DateTime nowUtc)
    {
        var nowWat = nowUtc.AddHours(1);
        DateTime due;
        switch (Frequency)
        {
            case Weekly:
            {
                var today = ((int)nowWat.DayOfWeek + 6) % 7 + 1; // 1 = Monday
                due = nowWat.Date.AddDays(-((today - DayOfWeek + 7) % 7)).AddHours(DueHourWat);
                if (due > nowWat) due = due.AddDays(-7);
                break;
            }
            case Yearly:
                due = new DateTime(nowWat.Year, Month, DayOfMonth, DueHourWat, 0, 0);
                if (due > nowWat) due = due.AddYears(-1);
                break;
            default:
                due = new DateTime(nowWat.Year, nowWat.Month, DayOfMonth, DueHourWat, 0, 0);
                if (due > nowWat) due = due.AddMonths(-1);
                break;
        }
        return DateTime.SpecifyKind(due.AddHours(-1), DateTimeKind.Utc);
    }

    /// <summary>The next due moment after <paramref name="nowUtc"/>, in UTC.</summary>
    public DateTime NextDueUtc(DateTime nowUtc)
    {
        var latest = LatestDueUtc(nowUtc);
        return Frequency switch
        {
            Weekly => latest.AddDays(7),
            Yearly => latest.AddYears(1),
            _ => latest.AddMonths(1)
        };
    }

    /// <summary>
    /// The ledger reference for the period that falls due at <paramref name="dueUtc"/>: DUES-2026-12 for the
    /// original schedule, DUES-K7QP-2026-12 for others, so two schedules never share a period.
    /// </summary>
    public string PeriodReference(DateTime dueUtc)
    {
        var wat = dueUtc.AddHours(1);
        var prefix = Id == OriginalId || string.IsNullOrEmpty(Id) ? ReferencePrefix : $"{ReferencePrefix}{Id}-";
        return Frequency switch
        {
            Weekly => $"{prefix}W{ISOWeek.GetYear(wat)}-{ISOWeek.GetWeekOfYear(wat):00}",
            Yearly => $"{prefix}{wat:yyyy}",
            _ => $"{prefix}{wat:yyyy-MM}"
        };
    }

    /// <summary>The note on each entry, e.g. "Dues for December 2026" or "Annual levy for 2027".</summary>
    public string PeriodNote(DateTime dueUtc) => $"{(string.IsNullOrWhiteSpace(Name) ? "Dues" : Name)} for {PeriodLabel(dueUtc)}";

    /// <summary>How the period reads to a person, e.g. "December 2026" or "the week of 14 Dec 2026".</summary>
    public string PeriodLabel(DateTime dueUtc)
    {
        var wat = dueUtc.AddHours(1);
        return Frequency switch
        {
            Weekly => $"the week of {wat.ToString("d MMM yyyy", En)}",
            Yearly => wat.ToString("yyyy", En),
            _ => wat.ToString("MMMM yyyy", En)
        };
    }

    /// <summary>Weekly references look like DUES-W2026-50: the next week's reminder replaces any follow-up.</summary>
    public static bool IsWeeklyReference(string? reference) =>
        reference is not null && WeeklyReference.IsMatch(reference);

    /// <summary>An entry a schedule raised: paying it keeps this reference, so the period is never raised twice.</summary>
    public static bool IsScheduleReference(string? reference) =>
        reference is not null && reference.StartsWith(ReferencePrefix, StringComparison.Ordinal);

    /// <summary>Midnight WAT on the day of <paramref name="nowUtc"/>, in UTC.</summary>
    public static DateTime StartOfWatDayUtc(DateTime nowUtc) =>
        DateTime.SpecifyKind(nowUtc.AddHours(1).Date.AddHours(-1), DateTimeKind.Utc);
}

/// <summary>One dues schedule as the API returns it, with when dues next fall due.</summary>
public sealed record OrgDuesScheduleResponse(
    string Id,
    string Name,
    bool Enabled,
    decimal Amount,
    string Currency,
    string Frequency,
    int DayOfWeek,
    int DayOfMonth,
    int Month,
    DateTime? NextDueUtc,
    bool OverPlanLimit);

/// <summary>
/// An organization's dues schedules, how many active members they apply to, and how many its plan
/// lets it have switched on at once (null = unlimited).
/// </summary>
public sealed record OrgDuesSchedulesResponse(
    IReadOnlyList<OrgDuesScheduleResponse> Schedules, int ActiveMembers, int? MaxEnabled, string PlanName);
