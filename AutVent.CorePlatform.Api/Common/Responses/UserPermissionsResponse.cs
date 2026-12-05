namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class UserPermissionsResponse
{
    public IReadOnlyCollection<string> Permissions { get; init; } = [];

    /// <summary>Module keys you can open in your workspace; null means every module (owners).</summary>
    public IReadOnlyCollection<string>? AllowedModules { get; init; }
}
