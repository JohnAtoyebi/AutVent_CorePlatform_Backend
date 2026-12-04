using AutVent.CorePlatform.Api.Common.Email;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AutVent.CorePlatform.Api.Services;

public sealed class SupportService(
    IUnitOfWork unitOfWork,
    IEmailProvider emailProvider,
    IOptions<EmailOptions> emailOptions,
    ILogger<SupportService> logger) : ISupportService
{
    public async Task<ApiResponse<string>> ContactAsync(ContactSupportRequest request, CancellationToken cancellationToken = default)
    {
        var fullName = request.FullName.Trim();
        var email = request.Email.Trim();
        var message = request.Message.Trim();

        if (string.IsNullOrWhiteSpace(fullName) ||
            string.IsNullOrWhiteSpace(email) ||
            string.IsNullOrWhiteSpace(message))
        {
            return ApiResponse<string>.Failed(
                StatusCodes.Status400BadRequest,
                "Full name, email, and message are required.");
        }

        // Persist first so admin inbox always receives merchant / public requests,
        // even when outbound email is misconfigured.
        var supportRequest = new SupportRequest
        {
            FullName = fullName,
            Email = email,
            Message = message,
            IsActive = true,
            IsResolved = false,
            CreatedBy = email,
            DateCreated = DateTime.UtcNow
        };

        await unitOfWork.CreateAsync(supportRequest, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var supportEmail = emailOptions.Value.SupportEmail;
        if (!string.IsNullOrWhiteSpace(supportEmail))
        {
            try
            {
                await emailProvider.SendAsync(
                    EmailTemplates.ContactSupport(
                        supportEmail,
                        fullName,
                        email,
                        message,
                        emailOptions),
                    cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Support request {Id} saved but notification email failed", supportRequest.Id);
            }
        }
        else
        {
            logger.LogWarning("Support request {Id} saved; SupportEmail is not configured", supportRequest.Id);
        }

        return ApiResponse<string>.Ok("Your message has been received. We will get back to you shortly.");
    }

    public async Task<ApiResponse<PagedResponse<SupportRequestResponse>>> GetAllAsync(PagedQueryRequest request, CancellationToken cancellationToken = default)
    {
        var pageNumber = Math.Max(1, request.PageNumber);
        var pageSize = Math.Clamp(request.PageSize <= 0 ? 20 : request.PageSize, 1, 100);

        var query = unitOfWork.Query<SupportRequest>()
            .Where(x => !x.IsDeleted);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim().ToLower();
            query = query.Where(x =>
                x.FullName.ToLower().Contains(search) ||
                x.Email.ToLower().Contains(search) ||
                x.Message.ToLower().Contains(search));
        }

        if (request.Filters is not null &&
            request.Filters.TryGetValue("isResolved", out var isResolvedFilter) &&
            bool.TryParse(isResolvedFilter, out var isResolved))
        {
            query = query.Where(x => x.IsResolved == isResolved);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        query = request.SortBy?.ToLower() switch
        {
            "oldest" => query.OrderBy(x => x.Id),
            _ => query.OrderByDescending(x => x.Id)
        };

        var items = await query
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new SupportRequestResponse
            {
                Id = x.Id,
                FullName = x.FullName,
                Email = x.Email,
                Message = x.Message,
                IsResolved = x.IsResolved,
                DateCreated = x.DateCreated,
                DateUpdated = x.DateUpdated
            })
            .ToListAsync(cancellationToken);

        var paged = new PagedResponse<SupportRequestResponse>
        {
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalPages = (int)Math.Ceiling(totalCount / (double)pageSize),
            Items = items
        };

        return ApiResponse<PagedResponse<SupportRequestResponse>>.Ok(paged);
    }
}
