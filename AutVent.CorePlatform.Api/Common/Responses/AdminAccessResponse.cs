namespace AutVent.CorePlatform.Api.Common.Responses;

/// <summary>The signed-in operator's admin sections, for the admin app's nav and page guards.</summary>
public sealed class AdminAccessResponse
{
    public string RoleName { get; init; } = string.Empty;

    public bool IsSuperAdmin { get; init; }

    public IReadOnlyList<string> Permissions { get; init; } = [];
}
