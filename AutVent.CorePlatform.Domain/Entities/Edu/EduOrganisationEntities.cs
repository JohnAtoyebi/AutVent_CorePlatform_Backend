namespace AutVent.CorePlatform.Domain.Entities;

public static class EduOrganisationStatus
{
    public const string Applied = "Applied";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
    public const string Suspended = "Suspended";
}

public static class EduOrganisationType
{
    public static readonly string[] All =
        ["Secondary school", "Tutorial centre", "College or university", "Religious organisation", "NGO or foundation", "Community group", "Other"];
}

/// <summary>
/// A school, tutorial centre, church or NGO following a group of students on Edu. It registers, AutVent approves it, then
/// students join with its code. It never owns students' accounts: see <see cref="EduOrganisationMember"/>.
/// </summary>
public class EduOrganisation : BaseEntity
{
    /// <summary>Who registered it. Only they can manage staff, the code and who's in it.</summary>
    public long OwnerUserId { get; set; }
    public string Name { get; set; } = string.Empty;
    /// <summary>One of <see cref="EduOrganisationType.All"/>.</summary>
    public string Type { get; set; } = string.Empty;
    /// <summary>ISO 3166-1 alpha-2 code, e.g. NG.</summary>
    public string Country { get; set; } = "NG";
    public string State { get; set; } = string.Empty;
    public string ContactName { get; set; } = string.Empty;
    public string ContactPhone { get; set; } = string.Empty;
    /// <summary>Roughly how many students they expect, as they told us.</summary>
    public int ExpectedStudents { get; set; }
    /// <summary>A website or social page, to help AutVent check them.</summary>
    public string? Website { get; set; }
    public string Status { get; set; } = EduOrganisationStatus.Applied;
    public string? ReviewNote { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }
    /// <summary>What students join with. Made when AutVent approves; null until then.</summary>
    public string? JoinCode { get; set; }
    /// <summary>What tutors join with; the owner then lets each one in.</summary>
    public string? TutorCode { get; set; }
    /// <summary>Off = neither code takes anyone new; the people already in stay. Email invitations still work.</summary>
    public bool JoiningOpen { get; set; } = true;
    /// <summary>Whether it earns AutVent's referral reward when people who signed up through it pay. Off until AutVent's admin turns it on.</summary>
    public bool ReferralEarnings { get; set; }
}

/// <summary>
/// A student in an organisation. The student joins by their own choice after being told what is shared, and can leave at any
/// time; leaving marks the row deleted. The organisation only sees practice and mocks started since <see cref="JoinedAtUtc"/>.
/// </summary>
public class EduOrganisationMember : BaseEntity
{
    public long OrganisationId { get; set; }
    public long UserId { get; set; }
    /// <summary>When the student agreed to share, and joined.</summary>
    public DateTime JoinedAtUtc { get; set; }
    /// <summary>The newest announcement this student has opened.</summary>
    public long NoticeReadId { get; set; }
    /// <summary>The newest message in their conversation the student has opened, and the newest the organisation has.</summary>
    public long StudentReadId { get; set; }
    public long OrganisationReadId { get; set; }
}

/// <summary>Something an organisation told all its students. A reply goes to the organisation only: see <see cref="EduOrganisationMessage"/>.</summary>
public class EduOrganisationNotice : BaseEntity
{
    public long OrganisationId { get; set; }
    public long AuthorUserId { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    /// <summary>Plain text. Blank lines separate paragraphs.</summary>
    public string Body { get; set; } = string.Empty;
    /// <summary>How many students it was also emailed to; null when it was only posted in Edu.</summary>
    public int? EmailedTo { get; set; }
}

public static class EduOrganisationRole
{
    public const string Student = "Student";
    public const string Tutor = "Tutor";
}

/// <summary>
/// A tutor (or anyone else on the team) in an organisation: sees its students, runs its courses and messages students. The
/// organisation vouches for its own tutors, so they don't apply to AutVent. One invited by email is in at once; one who used
/// the tutor code waits for the owner, since a code can be passed around.
/// </summary>
public class EduOrganisationStaff : BaseEntity
{
    public long OrganisationId { get; set; }
    public long UserId { get; set; }
    /// <summary>Null while waiting for the owner. They can see nothing until then.</summary>
    public DateTime? ApprovedAtUtc { get; set; }
}

/// <summary>An invitation sent by email, for a student or a tutor.</summary>
public class EduOrganisationInvite : BaseEntity
{
    public long OrganisationId { get; set; }
    /// <summary>Lower case. A tutor's invitation only works for an account with this email.</summary>
    public string Email { get; set; } = string.Empty;
    /// <summary>One of <see cref="EduOrganisationRole"/>.</summary>
    public string Role { get; set; } = EduOrganisationRole.Student;
    public string Token { get; set; } = string.Empty;
    public DateTime SentAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? AcceptedAtUtc { get; set; }
}

/// <summary>
/// A private message between one student and their organisation. All its tutors see the whole conversation, so no adult is
/// ever writing to a student alone; other students never see it.
/// </summary>
public class EduOrganisationMessage : BaseEntity
{
    public long OrganisationId { get; set; }
    public long StudentUserId { get; set; }
    public bool FromOrganisation { get; set; }
    public long AuthorUserId { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    /// <summary>The announcement a student is replying to.</summary>
    public long? NoticeId { get; set; }
}
