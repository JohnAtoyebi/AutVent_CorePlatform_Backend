namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class UserProfileResponse
{
    public long Id { get; init; }
    public string FullName { get; init; } = string.Empty;
    public string EmailAddress { get; init; } = string.Empty;
    public string PhoneNumber { get; init; } = string.Empty;
    public string? ReferralCode { get; init; }
    public bool IsActive { get; init; }
    public bool IsEmailVerified { get; init; }
    public string? ProfilePhotoUrl { get; init; }
    public DateTimeOffset MemberSince { get; init; }
    public DateTime? DateSuspended { get; init; }
    public bool TwoFactorEnabled { get; init; }
    public bool MustChangePassword { get; init; }
    /// <summary>Admin list only: what this person uses AutVent for.</summary>
    public List<UserUseResponse>? Uses { get; set; }
}

/// <summary>One thing a person uses AutVent for: an organization they own or work in, a school portal, or AutVent Edu.</summary>
public sealed class UserUseResponse
{
    /// <summary>The organization's type (Business, School, Ngo…) or "Edu".</summary>
    public string Type { get; init; } = string.Empty;
    /// <summary>The organization's name; for Edu, only when they run or teach in an organisation there.</summary>
    public string? Name { get; init; }
    /// <summary>Owner, Staff, Student, Parent, Tutor… Null when they joined Edu but haven't said yet. An Edu organisation's says how far its registration is.</summary>
    public string? Role { get; init; }
    public long? BusinessId { get; init; }
}
