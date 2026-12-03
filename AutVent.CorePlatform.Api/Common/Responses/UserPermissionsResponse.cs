namespace AutVent.CorePlatform.Api.Common.Responses;

public sealed class UserPermissionsResponse
{
    public IReadOnlyCollection<string> Permissions { get; init; } = [];
}
