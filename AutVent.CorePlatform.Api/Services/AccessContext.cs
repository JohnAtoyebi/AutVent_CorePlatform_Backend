using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace AutVent.CorePlatform.Api.Services;

public sealed class AccessContext(IHttpContextAccessor httpContextAccessor) : IAccessContext
{
    public bool IsPlatformAdmin =>
        httpContextAccessor.HttpContext?.User?.Claims.Any(c =>
            (c.Type == ClaimTypes.Role || c.Type == "role") &&
            c.Value.StartsWith("BackOffice", StringComparison.Ordinal)) == true;
}
