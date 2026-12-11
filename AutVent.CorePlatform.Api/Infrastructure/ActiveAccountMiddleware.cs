using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Infrastructure;

/// <summary>
/// Server-side enforcement of admin workspace controls for authenticated merchant traffic:
/// <list type="bullet">
/// <item>Suspended user or workspace → every request is rejected (owners and staff alike).</item>
/// <item>Locked workspace (admin access force "locked", or an expired/cancelled commerce
/// subscription not overridden to trial/active) → writes are rejected; reads still work.</item>
/// <item>Disabled modules → writes to an org resource are rejected once every module that
/// uses that resource is turned off.</item>
/// <item>Role modules → staff can't read or change an org resource unless their role can
/// open at least one module that uses it. Owners are never limited this way.</item>
/// </list>
/// Platform admins (BackOffice*) are exempt. The frontend mirrors these rules for UX; this
/// is the boundary that actually holds for direct API callers.
/// </summary>
public sealed class ActiveAccountMiddleware(RequestDelegate next)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Writes that stay allowed on a locked workspace (account, billing, help).</summary>
    private static readonly string[] LockExemptPrefixes =
    [
        "/api/authentication",
        "/api/user",
        "/api/billing",
        "/api/support",
        "/api/notification",
        "/api/onboarding",
        "/api/realtime",
        "/hubs",
    ];

    /// <summary>
    /// What a suspended workspace or a blocked member can still reach: signing in and out, their own
    /// profile and restriction details, and the chat with AutVent (the chat checks it's the owner).
    /// </summary>
    private static readonly string[] RestrictedExemptPrefixes =
    [
        "/api/authentication",
        "/api/user",
        "/api/support-chat",
        "/api/realtime",
        "/api/notification",
        "/hubs",
    ];

    /// <summary>
    /// /api/org/{segment} → module keys that use it (mirrors the frontend module bindings).
    /// A write is blocked only when none of these modules is enabled.
    /// </summary>
    private static readonly Dictionary<string, string[]> OrgSegmentModules = new(StringComparer.OrdinalIgnoreCase)
    {
        ["people"] = ["members", "membership", "volunteers", "students", "beneficiaries", "clients", "staff"],
        ["units"] = ["departments", "groups", "classes", "programmes"],
        ["unit-members"] = ["departments", "groups", "classes", "programmes"],
        ["events"] = ["events", "meetings", "timetable"],
        // /api/org/events/{id}/attendance — resolved separately below.
        ["attendance"] = ["attendance", "events", "meetings", "timetable"],
        ["assignments"] = ["events", "meetings", "timetable", "volunteers"],
        ["ledger"] = ["giving", "dues", "contributions", "donations", "fees", "expenses", "purchases"],
        ["projects"] = ["projects", "academics"],
        ["announcements"] = ["communication"],
        // Payment links: donations, dues and contributions (same pages, recorded as each).
        ["donation-links"] = ["donations", "dues", "contributions"],
        // Money received through Paystack and payouts: any role that can see a money module.
        ["transactions"] = ["giving", "dues", "contributions", "donations", "fees"],
        ["custom-fields"] = ["members", "membership", "volunteers", "students", "beneficiaries", "clients", "staff"],
    };

    public async Task InvokeAsync(HttpContext context, IUnitOfWork unitOfWork)
    {
        if (context.User.Identity?.IsAuthenticated == true && !IsPlatformAdmin(context.User))
        {
            var sub = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub)
                ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? context.User.FindFirstValue("sub");

            if (long.TryParse(sub, out var userId) && userId > 0)
            {
                var ct = context.RequestAborted;
                var user = await unitOfWork.Query<User>()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == userId, ct);

                if (user is null || !user.IsActive || user.DateSuspended is not null)
                {
                    await WriteForbiddenAsync(context, "AccountSuspended",
                        "This account has been suspended. Contact support.");
                    return;
                }

                var business = await ResolveBusinessAsync(unitOfWork, userId, ct);

                if (business is not null)
                {
                    var requestPath = context.Request.Path.Value ?? string.Empty;
                    var restrictedExempt = IsRestrictedExempt(requestPath);

                    if (IsSuspended(business) && !restrictedExempt)
                    {
                        await WriteForbiddenAsync(context, "WorkspaceSuspended",
                            "This workspace has been suspended. Contact support.");
                        return;
                    }

                    if (business.UserId != userId)
                    {
                        var member = await unitOfWork.Query<Staff>()
                            .AsNoTracking()
                            .Where(x => x.BusinessId == business.Id && x.UserId == userId && !x.IsDeleted)
                            .Select(x => new { x.RestrictionMode, x.RestrictedUntil })
                            .FirstOrDefaultAsync(ct);
                        if (member?.RestrictionMode is { } mode && RestrictionService.IsInForce(member.RestrictedUntil))
                        {
                            if (mode == RestrictionService.Blocked && !restrictedExempt)
                            {
                                await WriteForbiddenAsync(context, "MemberBlocked",
                                    "AutVent has paused your access to this workspace. Contact the workspace owner.");
                                return;
                            }
                            if (mode == RestrictionService.ViewOnly && IsWrite(context.Request.Method) && !IsLockExempt(requestPath))
                            {
                                await WriteForbiddenAsync(context, "MemberViewOnly",
                                    "AutVent has made your access view-only. Contact the workspace owner.");
                                return;
                            }
                        }
                    }
                    if (business.UserId != userId &&
                        !IsAccountPath(requestPath) &&
                        await IsOverTeamLimitAsync(unitOfWork, business, userId, ct))
                    {
                        await WriteForbiddenAsync(context, "TeamOverPlanLimit",
                            "This workspace has more team members than its plan allows, so your access is paused. Ask the owner to renew or upgrade the plan.");
                        return;
                    }

                    if (business.UserId != userId &&
                        OrgModulesFor(requestPath) is { } needed &&
                        !await RoleAllowsAsync(unitOfWork, userId, business.Id, needed, ct))
                    {
                        await WriteForbiddenAsync(context, "ModuleNotAllowed",
                            "Your role can't open this part of the workspace. Ask the owner for access.");
                        return;
                    }

                    if (IsWrite(context.Request.Method))
                    {
                        var path = context.Request.Path.Value ?? string.Empty;

                        var billingHidden = (await context.RequestServices
                            .GetRequiredService<IPlatformSettingsService>()
                            .GetConfigAsync(ct)).BillingHiddenTypes;
                        if (!IsLockExempt(path) && await IsLockedAsync(unitOfWork, business, billingHidden, ct))
                        {
                            await WriteForbiddenAsync(context, "WorkspaceLocked",
                                "This workspace is view-only. Upgrade or contact support to make changes.");
                            return;
                        }

                        if (IsOrgWriteToDisabledModule(path, business.EnabledModulesJson))
                        {
                            await WriteForbiddenAsync(context, "ModuleDisabled",
                                "This module is turned off for your workspace.");
                            return;
                        }
                    }
                }
            }
        }

        await next(context);
    }

    private static bool IsPlatformAdmin(ClaimsPrincipal user) =>
        user.Claims.Any(c =>
            (c.Type == ClaimTypes.Role || c.Type == "role") &&
            c.Value.StartsWith("BackOffice", StringComparison.Ordinal));

    private static bool IsWrite(string method) =>
        !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));

    /// <summary>Signing in and out and the user's own profile, which a paused team member still needs.</summary>
    private static bool IsAccountPath(string path) =>
        path.StartsWith("/api/authentication", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/api/user", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A team member beyond the plan's limit (after a downgrade or an unrenewed plan) loses access until
    /// there's room again. Nobody is deleted: renewing, upgrading or deactivating someone else brings them back.
    /// </summary>
    private static async Task<bool> IsOverTeamLimitAsync(IUnitOfWork unitOfWork, Business business, long userId, CancellationToken ct)
    {
        var maxStaff = (await PlanLimits.ForBusinessAsync(unitOfWork, business.Id, ct)).MaxStaff;
        if (maxStaff is null) return false;

        var withAccess = await PlanLimits.StaffWithAccessAsync(unitOfWork, business, maxStaff.Value, ct);
        if (withAccess is null) return false;

        var staffId = await unitOfWork.Query<Staff>()
            .AsNoTracking()
            .Where(x => x.BusinessId == business.Id && x.UserId == userId && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(ct);
        return staffId is null || !withAccess.Contains(staffId.Value);
    }

    private static bool IsRestrictedExempt(string path) =>
        RestrictedExemptPrefixes.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>Suspended by an admin, unless the end date they set has passed.</summary>
    private static bool IsSuspended(Business business) =>
        (!business.IsActive || business.DateSuspended is not null) && RestrictionService.IsInForce(business.RestrictedUntil);

    private static bool IsLockExempt(string path) =>
        LockExemptPrefixes.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>The workspace the user owns, or else the one they are active staff in.</summary>
    private static async Task<Business?> ResolveBusinessAsync(IUnitOfWork unitOfWork, long userId, CancellationToken ct)
    {
        var owned = await unitOfWork.Query<Business>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        if (owned is not null) return owned;

        // Same rule as PermissionAccessService.ResolveBusinessAsync, so these checks run against the
        // workspace the request will actually act on: a suspended or removed membership elsewhere
        // must not be the one that gets checked.
        var staffBusinessId = await unitOfWork.Query<Staff>()
            .AsNoTracking()
            .Where(x => x.UserId == userId && !x.IsDeleted && x.IsActive && x.Business != null && !x.Business.IsDeleted)
            .OrderBy(x => x.Id)
            .Select(x => (long?)x.BusinessId)
            .FirstOrDefaultAsync(ct);
        if (staffBusinessId is null) return null;

        return await unitOfWork.Query<Business>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == staffBusinessId.Value && !x.IsDeleted, ct);
    }

    /// <summary>
    /// Admin access force wins: locked → locked; trial/active → writable.
    /// Otherwise commerce businesses lock when their latest subscription is expired/cancelled.
    /// </summary>
    private static async Task<bool> IsLockedAsync(
        IUnitOfWork unitOfWork, Business business, IReadOnlySet<OrganizationType> billingHidden, CancellationToken ct)
    {
        var force = business.AccessForce?.Trim().ToLowerInvariant();
        if (force == "locked") return RestrictionService.IsInForce(business.RestrictedUntil);
        if (force is "trial" or "active") return false;
        // Every paying workspace goes view-only when its plan lapses. Types whose billing page is
        // hidden (set in the admin's Product settings) can't buy a plan, so locking them would leave no way back.
        if (billingHidden.Contains(business.OrganizationType)) return false;

        var status = await unitOfWork.Query<BusinessSubscription>()
            .AsNoTracking()
            .Where(x => x.BusinessId == business.Id && !x.IsDeleted)
            .OrderByDescending(x => x.Id)
            .Select(x => (SubscriptionStatus?)x.Status)
            .FirstOrDefaultAsync(ct);

        return status is SubscriptionStatus.Expired or SubscriptionStatus.Cancelled;
    }

    private static bool IsOrgWriteToDisabledModule(string path, string? enabledModulesJson)
    {
        var modules = OrgModulesFor(path);
        if (modules is null) return false;

        // null = inherit the vertical's defaults (nothing restricted).
        var enabled = BusinessModulesJson.Deserialize(enabledModulesJson);
        if (enabled is null) return false;

        return !modules.Any(m => enabled.Contains(m, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The modules that use an /api/org resource, or null for anything else.</summary>
    private static string[]? OrgModulesFor(string path)
    {
        const string orgPrefix = "/api/org/";
        if (!path.StartsWith(orgPrefix, StringComparison.OrdinalIgnoreCase)) return null;

        var parts = path[orgPrefix.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var segment = parts.Length >= 3 &&
                      parts[0].Equals("events", StringComparison.OrdinalIgnoreCase) &&
                      parts[2].Equals("attendance", StringComparison.OrdinalIgnoreCase)
            ? "attendance"
            : parts[0];
        return OrgSegmentModules.TryGetValue(segment, out var modules) ? modules : null;
    }

    /// <summary>True when the staff member's role can open one of these modules (or has no limit).</summary>
    private static async Task<bool> RoleAllowsAsync(
        IUnitOfWork unitOfWork, long userId, long businessId, string[] modules, CancellationToken ct)
    {
        var json = await unitOfWork.Query<Staff>()
            .AsNoTracking()
            .Where(x => x.UserId == userId && x.BusinessId == businessId && !x.IsDeleted)
            .Select(x => x.Role.AllowedModulesJson)
            .FirstOrDefaultAsync(ct);
        var allowed = BusinessModulesJson.Deserialize(json);
        if (allowed is null) return true;
        return modules.Any(m => allowed.Contains(m, StringComparer.OrdinalIgnoreCase));
    }

    private static async Task WriteForbiddenAsync(HttpContext context, string code, string message)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/json";
        var body = ApiResponse<object>.Failed(
            StatusCodes.Status403Forbidden,
            message,
            [new ApiError(code, message)]);
        await context.Response.WriteAsync(JsonSerializer.Serialize(body, JsonOptions));
    }
}
