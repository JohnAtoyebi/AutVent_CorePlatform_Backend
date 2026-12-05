namespace AutVent.CorePlatform.Domain.Enums;

/// <summary>What kind of message an announcement is. Shown to members and used to label the email.</summary>
public enum OrgAnnouncementCategory
{
    General = 1,
    Reminder = 2,
    Fundraising = 3,
    Meeting = 4,
    Event = 5,
    Urgent = 6
}
