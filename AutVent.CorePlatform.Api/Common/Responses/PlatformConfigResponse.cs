namespace AutVent.CorePlatform.Api.Common.Responses;

/// <summary>Public product settings the apps follow (no secrets).</summary>
public sealed class PlatformConfigResponse
{
    /// <summary>Workspace types people can pick when they sign up.</summary>
    public IReadOnlyCollection<string> OfferedTypes { get; init; } = [];

    /// <summary>Workspace types that don't see billing (and so never lock when a plan lapses).</summary>
    public IReadOnlyCollection<string> BillingHiddenTypes { get; init; } = [];

    public int TrialDays { get; init; }
    public string MaintenanceMessage { get; init; } = string.Empty;

    public static PlatformConfigResponse From(Services.PlatformConfig config) => new()
    {
        OfferedTypes = config.OfferedTypes.Select(x => x.ToString()).OrderBy(x => x).ToList(),
        BillingHiddenTypes = config.BillingHiddenTypes.Select(x => x.ToString()).OrderBy(x => x).ToList(),
        TrialDays = config.TrialDays,
        MaintenanceMessage = config.MaintenanceMessage
    };
}
