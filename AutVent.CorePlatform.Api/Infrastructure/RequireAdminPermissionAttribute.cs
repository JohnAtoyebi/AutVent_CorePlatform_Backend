using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace AutVent.CorePlatform.Api.Infrastructure;

/// <summary>
/// Limits an admin endpoint to operators granted one of the given admin.* permissions.
/// Runs after authentication, so the PlatformAdminOnly policy has already confirmed a
/// back-office role; this narrows it to the sections the super admin picked.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class RequireAdminPermissionAttribute(params string[] permissions) : Attribute, IAsyncAuthorizationFilter
{
    public IReadOnlyList<string> Permissions { get; } = permissions;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true) return; // [Authorize] answers 401.

        var sub = user.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!long.TryParse(sub, out var userId))
        {
            context.Result = Forbidden();
            return;
        }

        var access = context.HttpContext.RequestServices.GetRequiredService<IAdminAccessService>();
        var granted = await access.GetAccessAsync(userId, context.HttpContext.RequestAborted);
        if (granted.IsSuperAdmin || Permissions.Any(p => granted.Permissions.Contains(p))) return;

        context.Result = Forbidden();
    }

    private static ObjectResult Forbidden() =>
        new(ApiResponse<object>.Failed(
            StatusCodes.Status403Forbidden,
            "You don't have access to this section. Ask a super admin to grant it.",
            [new ApiError("AdminPermissionRequired", "Missing admin permission")]))
        {
            StatusCode = StatusCodes.Status403Forbidden
        };
}
