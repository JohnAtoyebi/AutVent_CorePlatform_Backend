using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Api.Realtime;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>
/// The chat between AutVent and a workspace owner: one thread per workspace. Owners write from
/// their workspace; operators with the Support section write from the admin portal and can start
/// a thread with any workspace. New messages are pushed live over <see cref="SupportChatHub"/>.
/// </summary>
public interface ISupportChatService
{
    Task<ApiResponse<SupportThreadResponse>> GetOwnerThreadAsync(long userId, CancellationToken cancellationToken = default);
    Task<ApiResponse<SupportMessageResponse>> OwnerSendAsync(long userId, SendSupportMessageRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<bool>> OwnerReadAsync(long userId, CancellationToken cancellationToken = default);

    Task<ApiResponse<IReadOnlyList<SupportConversationSummaryResponse>>> GetInboxAsync(bool unreadOnly, string? search, CancellationToken cancellationToken = default);
    Task<ApiResponse<SupportThreadResponse>> GetAdminThreadAsync(long businessId, CancellationToken cancellationToken = default);
    Task<ApiResponse<SupportMessageResponse>> AdminSendAsync(long operatorUserId, long businessId, SendSupportMessageRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<bool>> AdminReadAsync(long businessId, CancellationToken cancellationToken = default);
}

public sealed class SupportChatService(
    IUnitOfWork unitOfWork,
    ISupportChatNotifier notifier,
    INotificationService notificationService,
    IEmailProvider emailProvider,
    IOptions<EmailOptions> emailOptions,
    IOptions<AppOptions> appOptions,
    ILogger<SupportChatService> logger) : ISupportChatService
{
    public const int MaxBodyLength = 4000;
    private const int ThreadLimit = 200;

    public async Task<ApiResponse<SupportThreadResponse>> GetOwnerThreadAsync(long userId, CancellationToken cancellationToken = default)
    {
        var business = await OwnedBusinessAsync(userId, cancellationToken);
        if (business is null) return OwnerOnly<SupportThreadResponse>();
        return ApiResponse<SupportThreadResponse>.Ok(await ThreadAsync(business, cancellationToken));
    }

    public async Task<ApiResponse<SupportMessageResponse>> OwnerSendAsync(long userId, SendSupportMessageRequest request, CancellationToken cancellationToken = default)
    {
        if (BodyError(request.Body) is { } invalid) return ApiResponse<SupportMessageResponse>.Failed(StatusCodes.Status400BadRequest, invalid.Message, [invalid]);
        var business = await OwnedBusinessAsync(userId, cancellationToken);
        if (business is null) return OwnerOnly<SupportMessageResponse>();

        var conversation = await ConversationAsync(business.Id, create: true, cancellationToken);
        var message = await AddAsync(conversation!, userId, fromAutVent: false, request.Body, cancellationToken);
        return ApiResponse<SupportMessageResponse>.Created(message, "Message sent");
    }

    public async Task<ApiResponse<bool>> OwnerReadAsync(long userId, CancellationToken cancellationToken = default)
    {
        var business = await OwnedBusinessAsync(userId, cancellationToken);
        if (business is null) return OwnerOnly<bool>();

        var conversation = await ConversationAsync(business.Id, create: false, cancellationToken);
        if (conversation is not null && conversation.OwnerUnread > 0)
        {
            conversation.OwnerUnread = 0;
            unitOfWork.Update(conversation);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await notifier.ReadAsync(business.Id, byAutVent: false, cancellationToken);
        }
        return ApiResponse<bool>.Ok(true);
    }

    public async Task<ApiResponse<IReadOnlyList<SupportConversationSummaryResponse>>> GetInboxAsync(
        bool unreadOnly, string? search, CancellationToken cancellationToken = default)
    {
        var query = unitOfWork.Query<SupportConversation>()
            .AsNoTracking()
            .Where(x => !x.IsDeleted && x.LastMessageAt != null);
        if (unreadOnly) query = query.Where(x => x.AdminUnread > 0);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            query = query.Where(x => EF.Functions.ILike(x.Business.BusinessName, term) || EF.Functions.ILike(x.Business.User.FullName, term));
        }

        var rows = await query
            .OrderByDescending(x => x.AdminUnread > 0)
            .ThenByDescending(x => x.LastMessageAt)
            .Take(200)
            .Select(x => new SupportConversationSummaryResponse
            {
                BusinessId = x.BusinessId,
                BusinessName = x.Business.BusinessName,
                OwnerName = x.Business.User.FullName,
                LastMessageAt = x.LastMessageAt,
                LastMessagePreview = x.LastMessagePreview,
                LastFromAutVent = x.LastFromAutVent,
                AdminUnread = x.AdminUnread
            })
            .ToListAsync(cancellationToken);

        return ApiResponse<IReadOnlyList<SupportConversationSummaryResponse>>.Ok(rows);
    }

    public async Task<ApiResponse<SupportThreadResponse>> GetAdminThreadAsync(long businessId, CancellationToken cancellationToken = default)
    {
        var business = await unitOfWork.Query<Business>().AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == businessId && !x.IsDeleted, cancellationToken);
        if (business is null) return NotFound<SupportThreadResponse>();
        return ApiResponse<SupportThreadResponse>.Ok(await ThreadAsync(business, cancellationToken));
    }

    public async Task<ApiResponse<SupportMessageResponse>> AdminSendAsync(
        long operatorUserId, long businessId, SendSupportMessageRequest request, CancellationToken cancellationToken = default)
    {
        if (BodyError(request.Body) is { } invalid) return ApiResponse<SupportMessageResponse>.Failed(StatusCodes.Status400BadRequest, invalid.Message, [invalid]);
        var business = await unitOfWork.Query<Business>().AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == businessId && !x.IsDeleted, cancellationToken);
        if (business is null) return NotFound<SupportMessageResponse>();

        var conversation = await ConversationAsync(business.Id, create: true, cancellationToken);
        var wasAllRead = conversation!.OwnerUnread == 0;
        var message = await AddAsync(conversation, operatorUserId, fromAutVent: true, request.Body, cancellationToken);
        await TellOwnerAsync(business, message, emailToo: wasAllRead, cancellationToken);
        return ApiResponse<SupportMessageResponse>.Created(message, "Message sent");
    }

    public async Task<ApiResponse<bool>> AdminReadAsync(long businessId, CancellationToken cancellationToken = default)
    {
        var conversation = await ConversationAsync(businessId, create: false, cancellationToken);
        if (conversation is not null && conversation.AdminUnread > 0)
        {
            conversation.AdminUnread = 0;
            unitOfWork.Update(conversation);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await notifier.ReadAsync(businessId, byAutVent: true, cancellationToken);
        }
        return ApiResponse<bool>.Ok(true);
    }

    private async Task<SupportMessageResponse> AddAsync(
        SupportConversation conversation, long senderUserId, bool fromAutVent, string body, CancellationToken cancellationToken)
    {
        var text = body.Trim();
        var now = DateTime.UtcNow;
        var message = new SupportMessage
        {
            ConversationId = conversation.Id,
            SenderUserId = senderUserId,
            FromAutVent = fromAutVent,
            Body = text,
            IsActive = true,
            CreatedBy = senderUserId.ToString(),
            DateCreated = now
        };
        await unitOfWork.CreateAsync(message, cancellationToken);

        conversation.LastMessageAt = now;
        conversation.LastMessagePreview = text.Length > 160 ? text[..160] + "…" : text;
        conversation.LastFromAutVent = fromAutVent;
        if (fromAutVent) conversation.OwnerUnread++;
        else conversation.AdminUnread++;
        conversation.DateUpdated = now;
        unitOfWork.Update(conversation);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var senderName = await unitOfWork.Query<User>().Where(x => x.Id == senderUserId).Select(x => x.FullName).FirstOrDefaultAsync(cancellationToken);
        var response = new SupportMessageResponse
        {
            Id = message.Id,
            BusinessId = conversation.BusinessId,
            FromAutVent = fromAutVent,
            SenderName = SenderLabel(senderName, fromAutVent),
            Body = text,
            SentAt = now
        };
        await notifier.MessageAsync(response, cancellationToken);
        return response;
    }

    /// <summary>A bell notification for every AutVent message, and an email only for the first unread one so a busy chat doesn't flood their inbox.</summary>
    private async Task TellOwnerAsync(Business business, SupportMessageResponse message, bool emailToo, CancellationToken cancellationToken)
    {
        var owner = await unitOfWork.Query<User>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == business.UserId, cancellationToken);
        if (owner is null) return;

        try
        {
            await notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = owner.Id,
                BusinessId = business.Id,
                Type = NotificationType.General,
                Title = "New message from AutVent",
                Message = message.Body.Length > 200 ? message.Body[..200] + "…" : message.Body,
                ActionUrl = "/messages"
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not create chat notification for business {BusinessId}", business.Id);
        }

        if (!emailToo || string.IsNullOrWhiteSpace(owner.EmailAddress)) return;
        try
        {
            var link = $"{appOptions.Value.AutVentLoginUrl?.TrimEnd('/')}/messages";
            await emailProvider.SendAsync(EmailTemplates.AutVentNotice(
                owner.EmailAddress, owner.FullName,
                "You have a new message from AutVent",
                "New message from AutVent",
                [message.Body, "Reply from the Messages page in your workspace."],
                "Open messages", link, "support-chat-message", business.Id, emailOptions), cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not email chat message for business {BusinessId}", business.Id);
            if (emailOptions.Value.FailOnError) throw;
        }
    }

    private async Task<SupportThreadResponse> ThreadAsync(Business business, CancellationToken cancellationToken)
    {
        var owner = await unitOfWork.Query<User>().AsNoTracking()
            .Where(x => x.Id == business.UserId)
            .Select(x => new { x.FullName, x.EmailAddress })
            .FirstOrDefaultAsync(cancellationToken);
        var conversation = await unitOfWork.Query<SupportConversation>().AsNoTracking()
            .FirstOrDefaultAsync(x => x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);

        var messages = conversation is null
            ? []
            : (await unitOfWork.Query<SupportMessage>().AsNoTracking()
                .Where(x => x.ConversationId == conversation.Id && !x.IsDeleted)
                .OrderByDescending(x => x.Id)
                .Take(ThreadLimit)
                .Select(x => new { x.Id, x.FromAutVent, x.Body, x.DateCreated, SenderName = x.SenderUser.FullName })
                .ToListAsync(cancellationToken))
              .OrderBy(x => x.Id)
              .Select(x => new SupportMessageResponse
              {
                  Id = x.Id,
                  BusinessId = business.Id,
                  FromAutVent = x.FromAutVent,
                  SenderName = SenderLabel(x.SenderName, x.FromAutVent),
                  Body = x.Body,
                  SentAt = DateTime.SpecifyKind(x.DateCreated, DateTimeKind.Utc)
              })
              .ToList();

        return new SupportThreadResponse
        {
            BusinessId = business.Id,
            BusinessName = business.BusinessName,
            OwnerName = owner?.FullName ?? string.Empty,
            OwnerEmail = owner?.EmailAddress,
            OwnerUnread = conversation?.OwnerUnread ?? 0,
            AdminUnread = conversation?.AdminUnread ?? 0,
            Messages = messages
        };
    }

    private async Task<SupportConversation?> ConversationAsync(long businessId, bool create, CancellationToken cancellationToken)
    {
        var conversation = await unitOfWork.Query<SupportConversation>()
            .FirstOrDefaultAsync(x => x.BusinessId == businessId && !x.IsDeleted, cancellationToken);
        if (conversation is not null || !create) return conversation;

        conversation = new SupportConversation
        {
            BusinessId = businessId,
            IsActive = true,
            CreatedBy = "system",
            DateCreated = DateTime.UtcNow
        };
        await unitOfWork.CreateAsync(conversation, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return conversation;
    }

    private Task<Business?> OwnedBusinessAsync(long userId, CancellationToken cancellationToken) =>
        unitOfWork.Query<Business>().AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, cancellationToken);

    /// <summary>Owners see "Ada · AutVent" so they know a real person is answering.</summary>
    private static string SenderLabel(string? fullName, bool fromAutVent)
    {
        var first = (fullName ?? string.Empty).Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!fromAutVent) return fullName?.Trim() ?? "Owner";
        return string.IsNullOrWhiteSpace(first) ? "AutVent" : $"{first} · AutVent";
    }

    private static ApiError? BodyError(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return new ApiError("EmptyMessage", "Write a message first.", "body");
        if (body.Trim().Length > MaxBodyLength) return new ApiError("MessageTooLong", $"Keep messages under {MaxBodyLength} characters.", "body");
        return null;
    }

    private static ApiResponse<T> OwnerOnly<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status403Forbidden, "Only the workspace owner can chat with AutVent",
            [new ApiError("OwnerOnly", "Only the workspace owner can chat with AutVent")]);

    private static ApiResponse<T> NotFound<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Workspace not found",
            [new ApiError("BusinessNotFound", "No workspace found for this id")]);
}
