namespace AutVent.CorePlatform.Api.Common.Requests;

public sealed class UpdateBusinessModulesRequest
{
    public string[] EnabledModules { get; init; } = [];
}
