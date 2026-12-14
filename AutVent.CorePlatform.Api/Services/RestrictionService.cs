using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>
/// Restrictions AutVent puts on a whole workspace (suspend or view-only lock) or on single people
/// in it (view-only or blocked). Each carries a reason and an optional end date. The owner always
/// sees a workspace's reason; a restricted person sees their own; other staff only see that
/// AutVent restricted the workspace.
/// </summary>
public interface IRestrictionService
{
    Task<ApiResponse<MyRestrictionResponse>> GetMineAsync(long userId, CancellationToken cancellationToken = default);

    Task<ApiResponse<AdminWorkspaceRestrictionResponse>> GetWorkspaceAsync(long businessId, CancellationToken cancellationToken = default);

    Task<ApiResponse<int>> RestrictStaffAsync(long businessId, RestrictStaffRequest request, long actorUserId, CancellationToken cancellationToken = default);

    Task<ApiResponse<bool>> LiftStaffAsync(long businessId, long staffId, long actorUserId, CancellationToken cancellationToken = default);

    /// <summary>Tells the owner their workspace was suspended or locked, with the reason.</summary>
    Task NotifyWorkspaceRestrictedAsync(Business business, string state, CancellationToken cancellationToken = default);

    /// <summary>Tells the owner their workspace can be used normally again.</summary>
    Task NotifyWorkspaceLiftedAsync(Business business, CancellationToken cancellationToken = default);

    /// <summary>Lifts every restriction whose end date has passed. Returns how many were lifted.</summary>
    Task<int> LiftExpiredAsync(CancellationToken cancellationToken = default);
}

public sealed class RestrictionService(
    IUnitOfWork unitOfWork,
    IAuditLogService auditLogService,
    INotificationService notificationService,
    IEmailProvider emailProvider,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions,
    ILogger<RestrictionService> logger) : IRestrictionService
{
    private const string SystemActor = "system";
    public const string ViewOnly = "ViewOnly";
    public const string Blocked = "Blocked";
    public const int ReasonMaxLength = 500;

    /// <summary>A restriction with an end date in the past no longer applies, even before the sweep clears it.</summary>
    public static bool IsInForce(DateTime? until) => until is null || until > DateTime.UtcNow;

    /// <summary>Checks the reason and end date admins give for any restriction.</summary>
    public static ApiError? Validate(string? reason, DateTime? until)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            return new ApiError("ReasonRequired", "Say why, so the owner understands what to fix.", "reason");
        if (reason.Trim().Length > ReasonMaxLength)
            return new ApiError("ReasonTooLong", $"Keep the reason under {ReasonMaxLength} characters.", "reason");
        if (until is not null && until <= DateTime.UtcNow)
            return new ApiError("UntilInPast", "The end date must be in the future.", "until");
        return null;
    }

    public async Task<ApiResponse<MyRestrictionResponse>> GetMineAsync(long userId, CancellationToken cancellationToken = default)
    {
        var owned = await unitOfWork.Query<Business>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, cancellationToken);

        Staff? staff = null;
        var business = owned;
        if (business is null)
        {
            staff = await unitOfWork.Query<Staff>()
                .AsNoTracking()
                .Include(x => x.Business)
                .Where(x => x.UserId == userId && !x.IsDeleted && x.IsActive && !x.Business.IsDeleted)
                .OrderBy(x => x.Id)
                .FirstOrDefaultAsync(cancellationToken);
            business = staff?.Business;
        }

        if (business is null) return ApiResponse<MyRestrictionResponse>.Ok(new MyRestrictionResponse());

        var isOwner = business.UserId == userId;
        var ownerName = isOwner
            ? null
            : await unitOfWork.Query<User>().Where(x => x.Id == business.UserId).Select(x => x.FullName).FirstOrDefaultAsync(cancellationToken);
        var chatUnread = isOwner
            ? await unitOfWork.Query<SupportConversation>()
                .Where(x => x.BusinessId == business.Id)
                .Select(x => x.OwnerUnread)
                .FirstOrDefaultAsync(cancellationToken)
            : 0;

        return ApiResponse<MyRestrictionResponse>.Ok(new MyRestrictionResponse
        {
            BusinessId = business.Id,
            BusinessName = business.BusinessName,
            IsOwner = isOwner,
            OwnerName = ownerName,
            ChatUnread = chatUnread,
            Workspace = WorkspaceStateOf(business) is { } state
                ? new WorkspaceRestrictionResponse
                {
                    State = state,
                    Reason = isOwner ? business.RestrictionReason : null,
                    Until = business.RestrictedUntil
                }
                : null,
            Member = staff is not null && staff.RestrictionMode is not null && IsInForce(staff.RestrictedUntil)
                ? new MemberRestrictionResponse
                {
                    Mode = staff.RestrictionMode,
                    Reason = staff.RestrictionReason,
                    Until = staff.RestrictedUntil
                }
                : null
        });
    }

    /// <summary>Suspended or ViewOnly when AutVent restricted the whole workspace and it hasn't lapsed; else null.</summary>
    public static string? WorkspaceStateOf(Business business)
    {
        if (!IsInForce(business.RestrictedUntil)) return null;
        if (!business.IsActive || business.DateSuspended is not null) return "Suspended";
        if (string.Equals(business.AccessForce, "locked", StringComparison.OrdinalIgnoreCase)) return ViewOnly;
        return null;
    }

    public async Task<ApiResponse<AdminWorkspaceRestrictionResponse>> GetWorkspaceAsync(long businessId, CancellationToken cancellationToken = default)
    {
        var business = await unitOfWork.Query<Business>()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == businessId && !x.IsDeleted, cancellationToken);
        if (business is null) return NotFound<AdminWorkspaceRestrictionResponse>();

        var state = WorkspaceStateOf(business);
        return ApiResponse<AdminWorkspaceRestrictionResponse>.Ok(new AdminWorkspaceRestrictionResponse
        {
            Suspended = state == "Suspended",
            Locked = string.Equals(business.AccessForce, "locked", StringComparison.OrdinalIgnoreCase) && IsInForce(business.RestrictedUntil),
            Reason = state is null ? null : business.RestrictionReason,
            Until = state is null ? null : business.RestrictedUntil
        });
    }

    public async Task<ApiResponse<int>> RestrictStaffAsync(
        long businessId, RestrictStaffRequest request, long actorUserId, CancellationToken cancellationToken = default)
    {
        var mode = request.Mode?.Trim();
        mode = string.Equals(mode, ViewOnly, StringComparison.OrdinalIgnoreCase) ? ViewOnly
            : string.Equals(mode, Blocked, StringComparison.OrdinalIgnoreCase) ? Blocked
            : null;
        if (mode is null)
            return ApiResponse<int>.Failed(StatusCodes.Status400BadRequest, "Choose View only or Blocked",
                [new ApiError("InvalidMode", "Mode must be ViewOnly or Blocked", "mode")]);
        if (Validate(request.Reason, request.Until) is { } invalid)
            return ApiResponse<int>.Failed(StatusCodes.Status400BadRequest, invalid.Message, [invalid]);
        if (request.StaffIds.Count == 0)
            return ApiResponse<int>.Failed(StatusCodes.Status400BadRequest, "Pick at least one person",
                [new ApiError("NoStaff", "Pick at least one person", "staffIds")]);

        var business = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.Id == businessId && !x.IsDeleted, cancellationToken);
        if (business is null) return NotFound<int>();

        var ids = request.StaffIds.Distinct().ToList();
        var staff = await unitOfWork.Query<Staff>()
            .Where(x => x.BusinessId == businessId && !x.IsDeleted && ids.Contains(x.Id))
            .ToListAsync(cancellationToken);
        if (staff.Count != ids.Count)
            return ApiResponse<int>.Failed(StatusCodes.Status404NotFound, "Someone you picked isn't in this workspace",
                [new ApiError("StaffNotFound", "One or more people aren't in this workspace", "staffIds")]);
        if (staff.Any(x => x.UserId == business.UserId))
            return ApiResponse<int>.Failed(StatusCodes.Status400BadRequest,
                "The owner can't be restricted on their own. Suspend or lock the workspace instead.",
                [new ApiError("OwnerNotRestrictable", "Restrict the workspace to limit its owner", "staffIds")]);

        var reason = request.Reason!.Trim();
        foreach (var member in staff)
        {
            member.RestrictionMode = mode;
            member.RestrictionReason = reason;
            member.RestrictedUntil = request.Until;
            member.UpdatedBy = actorUserId.ToString();
            member.DateUpdated = DateTime.UtcNow;
            unitOfWork.Update(member);
        }
        // Blocked people lose their sessions now rather than when their token runs out.
        foreach (var member in staff.Where(x => mode == Blocked && x.UserId is not null))
        {
            await RefreshTokenRevocation.RevokeAllForUserAsync(unitOfWork, member.UserId!.Value, cancellationToken);
        }
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var owner = await unitOfWork.Query<User>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == business.UserId, cancellationToken);
        var what = mode == Blocked ? "can't open" : "can view but not change";
        foreach (var member in staff)
        {
            await auditLogService.LogAsync(actorUserId, AuditAction.MemberRestricted, nameof(Staff),
                $"AutVent restricted {member.FullName} ({mode}){UntilText(request.Until)}: {reason}",
                businessId: business.Id, entityId: member.Id, cancellationToken: cancellationToken);

            if (member.UserId is { } memberUserId)
            {
                await NotifyAsync(memberUserId, business.Id, "AutVent restricted your access",
                    $"You {what} {business.BusinessName}{UntilText(request.Until)}. Reason: {reason}", "/dashboard", cancellationToken);
            }
            await EmailAsync(member.EmailAddress, member.FullName,
                $"Your access to {business.BusinessName} has been restricted",
                "Your access has been restricted",
                [
                    $"AutVent has restricted your access to {business.BusinessName}: you {what} it{UntilText(request.Until)}.",
                    $"Reason: {reason}",
                    "If you have questions, contact the workspace owner."
                ],
                "member-restricted", business.Id, cancellationToken);
        }

        if (owner is not null)
        {
            var names = string.Join(", ", staff.Select(x => x.FullName));
            await NotifyAsync(owner.Id, business.Id, "AutVent restricted people in your workspace",
                $"{names}: {(mode == Blocked ? "blocked" : "view only")}{UntilText(request.Until)}. Reason: {reason}",
                "/staff-management", cancellationToken);
            await EmailAsync(owner.EmailAddress, owner.FullName,
                $"AutVent restricted people in {business.BusinessName}",
                "People in your workspace were restricted",
                [
                    $"AutVent has restricted {names} in {business.BusinessName}: they {what} the workspace{UntilText(request.Until)}.",
                    $"Reason: {reason}",
                    "Reply in the AutVent chat inside your workspace if you'd like to discuss it."
                ],
                "member-restricted-owner", business.Id, cancellationToken);
        }

        return ApiResponse<int>.Ok(staff.Count, staff.Count == 1 ? "Person restricted" : $"{staff.Count} people restricted");
    }

    public async Task<ApiResponse<bool>> LiftStaffAsync(long businessId, long staffId, long actorUserId, CancellationToken cancellationToken = default)
    {
        var member = await unitOfWork.Query<Staff>()
            .Include(x => x.Business)
            .FirstOrDefaultAsync(x => x.Id == staffId && x.BusinessId == businessId && !x.IsDeleted, cancellationToken);
        if (member is null) return NotFound<bool>();
        if (member.RestrictionMode is null)
            return ApiResponse<bool>.Failed(StatusCodes.Status400BadRequest, "This person isn't restricted",
                [new ApiError("NotRestricted", "This person isn't restricted")]);

        await LiftMemberAsync(member, actorUserId.ToString(), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await auditLogService.LogAsync(actorUserId, AuditAction.MemberRestrictionLifted, nameof(Staff),
            $"AutVent lifted the restriction on {member.FullName}.",
            businessId: businessId, entityId: member.Id, cancellationToken: cancellationToken);
        return ApiResponse<bool>.Ok(true, "Restriction lifted");
    }

    public async Task NotifyWorkspaceRestrictedAsync(Business business, string state, CancellationToken cancellationToken = default)
    {
        var owner = await unitOfWork.Query<User>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == business.UserId, cancellationToken);
        if (owner is null) return;

        var suspended = state == "Suspended";
        var what = suspended
            ? "suspended: nobody in it can use it"
            : "made view-only: your team can look at everything but can't change anything";
        var reason = business.RestrictionReason ?? "No reason given.";

        await NotifyAsync(owner.Id, business.Id,
            suspended ? "AutVent suspended your workspace" : "AutVent made your workspace view-only",
            $"Reason: {reason}{UntilText(business.RestrictedUntil)}", "/dashboard", cancellationToken);
        await EmailAsync(owner.EmailAddress, owner.FullName,
            suspended ? $"{business.BusinessName} has been suspended" : $"{business.BusinessName} is now view-only",
            suspended ? "Your workspace has been suspended" : "Your workspace is view-only",
            [
                $"AutVent has {what}{UntilText(business.RestrictedUntil)}.",
                $"Reason: {reason}",
                "Sign in and open the AutVent chat to talk to us about it."
            ],
            suspended ? "workspace-suspended" : "workspace-locked", business.Id, cancellationToken);
    }

    /// <summary>The "your workspace is back to normal" email to the owner.</summary>
    public static EmailMessage LiftedNotice(
        string toEmail, string fullName, Business business, string? loginUrl, IOptions<EmailOptions> emailOptions) =>
        EmailTemplates.AutVentNotice(
            toEmail, fullName,
            $"{business.BusinessName} is back to normal",
            "Your workspace is back to normal",
            [$"AutVent lifted the restriction on {business.BusinessName}. You and your team can use it as before."],
            "Open AutVent", loginUrl, "workspace-restriction-lifted", business.Id, emailOptions);

    public async Task NotifyWorkspaceLiftedAsync(Business business, CancellationToken cancellationToken = default)
    {
        var owner = await unitOfWork.Query<User>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == business.UserId, cancellationToken);
        if (owner is null) return;

        await NotifyAsync(owner.Id, business.Id, "Your workspace is back to normal",
            $"AutVent lifted the restriction on {business.BusinessName}.", "/dashboard", cancellationToken);
        if (string.IsNullOrWhiteSpace(owner.EmailAddress)) return;
        try
        {
            await emailProvider.SendAsync(
                LiftedNotice(owner.EmailAddress.Trim(), owner.FullName, business, appOptions.Value.AutVentLoginUrl, emailOptions),
                cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send {Kind} email for business {BusinessId}", "workspace-restriction-lifted", business.Id);
            if (emailOptions.Value.FailOnError) throw;
        }
    }

    public async Task<int> LiftExpiredAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var lifted = 0;

        var businesses = await unitOfWork.Query<Business>()
            .Where(x => !x.IsDeleted && x.RestrictedUntil != null && x.RestrictedUntil <= now)
            .ToListAsync(cancellationToken);
        foreach (var business in businesses)
        {
            var wasRestricted = !business.IsActive || business.DateSuspended is not null ||
                                string.Equals(business.AccessForce, "locked", StringComparison.OrdinalIgnoreCase);
            if (!business.IsActive || business.DateSuspended is not null)
            {
                business.IsActive = true;
                business.DateSuspended = null;
            }
            if (string.Equals(business.AccessForce, "locked", StringComparison.OrdinalIgnoreCase))
            {
                business.AccessForce = null;
            }
            business.RestrictionReason = null;
            business.RestrictedUntil = null;
            business.UpdatedBy = SystemActor;
            business.DateUpdated = now;
            unitOfWork.Update(business);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            if (!wasRestricted) continue;
            lifted++;
            await auditLogService.LogAsync(business.UserId, AuditAction.WorkspaceRestrictionLifted, nameof(Business),
                $"The restriction on '{business.BusinessName}' reached its end date and lifted.",
                businessId: business.Id, entityId: business.Id, cancellationToken: cancellationToken);
            await NotifyWorkspaceLiftedAsync(business, cancellationToken);
        }

        var staff = await unitOfWork.Query<Staff>()
            .Include(x => x.Business)
            .Where(x => !x.IsDeleted && x.RestrictionMode != null && x.RestrictedUntil != null && x.RestrictedUntil <= now)
            .ToListAsync(cancellationToken);
        foreach (var member in staff)
        {
            await LiftMemberAsync(member, SystemActor, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            lifted++;
            await auditLogService.LogAsync(member.Business.UserId, AuditAction.MemberRestrictionLifted, nameof(Staff),
                $"The restriction on {member.FullName} reached its end date and lifted.",
                businessId: member.BusinessId, entityId: member.Id, cancellationToken: cancellationToken);
        }

        return lifted;
    }

    private async Task LiftMemberAsync(Staff member, string actor, CancellationToken cancellationToken)
    {
        member.RestrictionMode = null;
        member.RestrictionReason = null;
        member.RestrictedUntil = null;
        member.UpdatedBy = actor;
        member.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(member);

        if (member.UserId is { } userId)
        {
            await NotifyAsync(userId, member.BusinessId, "Your access is back to normal",
                $"AutVent lifted the restriction on your access to {member.Business.BusinessName}.", "/dashboard", cancellationToken);
        }
    }

    private async Task NotifyAsync(long userId, long businessId, string title, string message, string actionUrl, CancellationToken cancellationToken)
    {
        try
        {
            await notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = userId,
                BusinessId = businessId,
                Type = NotificationType.General,
                Title = title,
                Message = message.Length > 480 ? message[..480] + "…" : message,
                ActionUrl = actionUrl
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not create restriction notification for user {UserId}", userId);
        }
    }

    private async Task EmailAsync(
        string? toEmail, string fullName, string subject, string title, IEnumerable<string> paragraphs,
        string kind, long businessId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(toEmail)) return;
        try
        {
            await emailProvider.SendAsync(EmailTemplates.AutVentNotice(
                toEmail.Trim(), fullName, subject, title, paragraphs,
                "Open AutVent", appOptions.Value.AutVentLoginUrl, kind, businessId, emailOptions), cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send {Kind} email for business {BusinessId}", kind, businessId);
            if (emailOptions.Value.FailOnError) throw;
        }
    }

    private static string UntilText(DateTime? until) =>
        until is null ? string.Empty : $" until {until.Value:d MMM yyyy, HH:mm} UTC";

    private static ApiResponse<T> NotFound<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Not found",
            [new ApiError("NotFound", "No workspace or person found for this id")]);
}
