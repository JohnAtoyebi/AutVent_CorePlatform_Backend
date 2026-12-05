using System.Text.Json;

namespace AutVent.CorePlatform.Api.Common;

/// <summary>
/// Which automatic emails an organization sends to its people. Stored as JSON on
/// Business.MemberEmailSettingsJson; a missing value means the default below.
/// Announcements are not here: each announcement chooses whether to email members.
/// </summary>
public sealed class OrgEmailSettings
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Welcome email when a member or volunteer is added with an email address.</summary>
    public bool Welcome { get; set; } = true;

    /// <summary>Receipt when giving, dues, a donation or a contribution is recorded as paid.</summary>
    public bool PaymentReceipts { get; set; } = true;

    /// <summary>Reminder when dues are pending, then every 7 days (at most 3 times).</summary>
    public bool DuesReminders { get; set; } = true;

    /// <summary>Notice to members when a meeting or event is scheduled.</summary>
    public bool EventNotices { get; set; } = true;

    /// <summary>Reminder to members the day before a meeting or event.</summary>
    public bool EventReminders { get; set; } = true;

    /// <summary>Email to volunteers when they're given a duty, and a reminder the day before.</summary>
    public bool VolunteerDuty { get; set; } = true;

    /// <summary>Email to a person when they're added to a programme (or another group).</summary>
    public bool ProgrammeAssignments { get; set; } = true;

    /// <summary>Monday summary to the organization's owner.</summary>
    public bool WeeklySummary { get; set; } = true;

    public static OrgEmailSettings Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new OrgEmailSettings();
        try
        {
            return JsonSerializer.Deserialize<OrgEmailSettings>(json, Json) ?? new OrgEmailSettings();
        }
        catch (JsonException)
        {
            return new OrgEmailSettings();
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}
