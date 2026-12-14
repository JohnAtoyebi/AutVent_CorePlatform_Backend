namespace AutVent.CorePlatform.Api.Infrastructure.Email;

/// <summary>One automatic email job: what it sends, when, and to whom.</summary>
public sealed record EmailJob(
    string Key,
    string Name,
    string What,
    string When,
    string Who,
    string Product,
    IReadOnlyList<string> Kinds);

/// <summary>
/// Every email the platform sends on its own (or at a time someone picked), grouped into jobs an admin can
/// pause. The keys match EmailMessage.Kind. Emails people trigger and need now (sign-in codes, resets,
/// invites, receipts) are deliberately not here, so they can never be held.
/// </summary>
public static class EmailJobs
{
    /// <summary>The pause key that holds every job at once.</summary>
    public const string All = "all";

    public static readonly IReadOnlyList<EmailJob> List =
    [
        new("announcement", "Announcement emails",
            "An announcement a workspace posted, emailed to its people.",
            "When the owner posts it, or at the time they picked. The scheduler checks every 5 minutes.",
            "The announcement's audience: everyone, a programme or picked people.",
            "Organizations", ["announcement"]),
        new("event-notice", "New and updated event notices",
            "\"New event\" and \"Updated\" emails for meetings and events.",
            "When the event is created or changed, or at the notice time the owner picked.",
            "The event's audience: members (and staff for companies), or picked people.",
            "Organizations", ["event-notice", "event-update"]),
        new("event-reminder", "Event reminders",
            "\"Reminder: ... is tomorrow\" for each upcoming meeting or event.",
            "Automatically, about 24 hours before it starts (not for events created in the last 12 hours).",
            "The event's audience.",
            "Organizations", ["event-reminder"]),
        new("duty-reminder", "Volunteer duty reminders",
            "\"You're on duty\" reminders for people assigned a duty at an event.",
            "Automatically, about 24 hours before the event.",
            "Each volunteer with a duty at the event.",
            "Organizations", ["duty-reminder"]),
        new("dues-reminder", "Dues and contribution reminders",
            "What a member owes, each period, and their own pay link.",
            "Automatically: when dues are raised (recurring dues) or recorded as owed, then every 7 days, at most 3 times (weekly dues once).",
            "Each member who owes, one email covering everything they owe.",
            "Organizations", ["dues-reminder"]),
        new("weekly-summary", "Owner weekly summary",
            "The owner's summary of last week: new people, money in, dues owed, events coming up.",
            "Mondays from 8am WAT.",
            "Each organization's owner.",
            "Organizations", ["weekly-summary"]),
        new("edu-weekly", "Edu parents' weekly summary",
            "How each child practised last week on AutVent Edu.",
            "Mondays from 8am WAT.",
            "Parents who follow a student and want the summary.",
            "Edu", ["edu-weekly"]),
        new("plan-renewal-reminder", "Plan renewal reminders",
            "\"Your plan ends on ...\": plans don't renew by themselves.",
            "Automatically, 7 days and 1 day before a paid plan ends (checked hourly).",
            "The workspace owner.",
            "Billing", ["plan-renewal-reminder"]),
        new("restriction-lifted", "Restriction lifted notices",
            "Tells an owner their workspace's suspension or lock has ended.",
            "Automatically, when a restriction reaches its end date (checked every minute), or when an admin lifts it.",
            "The workspace owner.",
            "Platform", ["workspace-restriction-lifted"]),
    ];

    private static readonly Dictionary<string, EmailJob> ByKind =
        List.SelectMany(j => j.Kinds.Select(k => (k, j))).ToDictionary(x => x.k, x => x.j, StringComparer.Ordinal);

    /// <summary>The job an email of this kind belongs to, or null when it can never be paused.</summary>
    public static EmailJob? ForKind(string? kind) =>
        kind is not null && ByKind.TryGetValue(kind, out var job) ? job : null;

    public static EmailJob? Find(string key) => List.FirstOrDefault(j => j.Key == key);
}
