using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Services;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Realtime;

/// <summary>
/// Live delivery for the AutVent chat. Messages are sent over the REST endpoints (so they are
/// validated and saved in one place); this hub only pushes them out. AutVent operators with the
/// Support section join the "admins" group; a workspace owner joins their own workspace's group.
/// Anyone else is turned away.
/// </summary>
[Authorize]
public sealed class SupportChatHub(IAdminAccessService adminAccess, IUnitOfWork unitOfWork) : Hub
{
    public const string Path = "/hubs/support-chat";
    public const string AdminsGroup = "support-admins";
    public static string WorkspaceGroup(long businessId) => $"support-biz-{businessId}";

    private const string SideKey = "side";
    private const string BusinessKey = "businessId";

    public override async Task OnConnectedAsync()
    {
        var userId = UserIdOf(Context.User);
        if (userId is null)
        {
            Context.Abort();
            return;
        }

        var access = await adminAccess.GetAccessAsync(userId.Value, Context.ConnectionAborted);
        if (access.IsSuperAdmin || access.Permissions.Contains("admin.support"))
        {
            Context.Items[SideKey] = "admin";
            await Groups.AddToGroupAsync(Context.ConnectionId, AdminsGroup);
            return;
        }

        var businessId = await unitOfWork.Query<Business>()
            .Where(x => x.UserId == userId.Value && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(Context.ConnectionAborted);
        if (businessId is null)
        {
            Context.Abort();
            return;
        }

        Context.Items[SideKey] = "owner";
        Context.Items[BusinessKey] = businessId.Value;
        await Groups.AddToGroupAsync(Context.ConnectionId, WorkspaceGroup(businessId.Value));
    }

    /// <summary>Shows "typing…" on the other side. Operators pass the workspace they're writing to.</summary>
    public async Task Typing(long? businessId)
    {
        if (Context.Items.TryGetValue(SideKey, out var side) && side as string == "admin" && businessId is > 0)
        {
            await Clients.Group(WorkspaceGroup(businessId.Value)).SendAsync("typing", new { businessId, fromAutVent = true });
            // Other operators see a colleague is already replying.
            await Clients.OthersInGroup(AdminsGroup).SendAsync("typing", new { businessId, fromAutVent = true });
            return;
        }

        if (Context.Items.TryGetValue(BusinessKey, out var own) && own is long ownBusinessId)
        {
            await Clients.Group(AdminsGroup).SendAsync("typing", new { businessId = ownBusinessId, fromAutVent = false });
        }
    }

    private static long? UserIdOf(ClaimsPrincipal? user)
    {
        var sub = user?.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? user?.FindFirstValue(ClaimTypes.NameIdentifier);
        return long.TryParse(sub, out var id) ? id : null;
    }
}

/// <summary>Pushes chat events to whoever is connected.</summary>
public interface ISupportChatNotifier
{
    Task MessageAsync(SupportMessageResponse message, CancellationToken cancellationToken = default);
    Task ReadAsync(long businessId, bool byAutVent, CancellationToken cancellationToken = default);
}

public sealed class SupportChatNotifier(IHubContext<SupportChatHub> hub, ILogger<SupportChatNotifier> logger) : ISupportChatNotifier
{
    public async Task MessageAsync(SupportMessageResponse message, CancellationToken cancellationToken = default)
    {
        try
        {
            await hub.Clients.Groups(SupportChatHub.AdminsGroup, SupportChatHub.WorkspaceGroup(message.BusinessId))
                .SendAsync("message", message, cancellationToken);
        }
        catch (Exception ex)
        {
            // The message is saved either way; people just see it on their next load.
            logger.LogWarning(ex, "Could not push chat message {MessageId}", message.Id);
        }
    }

    public async Task ReadAsync(long businessId, bool byAutVent, CancellationToken cancellationToken = default)
    {
        try
        {
            await hub.Clients.Groups(SupportChatHub.AdminsGroup, SupportChatHub.WorkspaceGroup(businessId))
                .SendAsync("read", new { businessId, byAutVent }, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not push chat read receipt for business {BusinessId}", businessId);
        }
    }
}
