using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>Ratings people gave Edu, and which may be shown on the website. See EduService.Reviews.</summary>
public sealed partial class AdminEduService
{
    /// <summary>Waiting on an admin: new, and they wrote something and agreed to share it.</summary>
    private IQueryable<EduReview> ReviewsToDecide => unitOfWork.Query<EduReview>().Where(x => !x.IsDeleted && x.Status == EduReviewStatus.New && x.CanShare && x.Comment != null);

    /// <summary>A page of ratings, newest first. The figures at the top are always for every rating, whatever the filter.</summary>
    public async Task<ApiResponse<object>> ReviewsAsync(string? status, int? stars, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize <= 0 ? 25 : pageSize);
        var rated = unitOfWork.Query<EduReview>().AsNoTracking().Where(x => !x.IsDeleted && x.Status != EduReviewStatus.Skipped);
        var byStars = await rated.GroupBy(x => x.Stars).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var count = byStars.Values.Sum();

        var q = rated;
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(x => x.Status == status);
        if (stars is >= 1 and <= 5) q = q.Where(x => x.Stars == stars);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.RatedAtUtc).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = rows.Select(x => x.UserId).ToList();
        var emails = await unitOfWork.Query<User>().AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.EmailAddress }).ToDictionaryAsync(x => x.Id, x => x.EmailAddress, ct);
        return Ok(new
        {
            total, page, pageSize,
            stats = new
            {
                count,
                average = count == 0 ? (double?)null : Math.Round(byStars.Sum(x => x.Key * x.Value) / (double)count, 1),
                byStars = Enumerable.Range(1, 5).Select(s => new { stars = s, count = byStars.GetValueOrDefault(s) }).ToList(),
                toDecide = await ReviewsToDecide.CountAsync(ct),
                approved = await rated.CountAsync(x => x.Status == EduReviewStatus.Approved, ct),
            },
            settings = await edu.GetReviewSettingsAsync(ct),
            reviews = rows.Select(x => new
            {
                x.Id, x.UserId, name = x.UserName, email = emails.GetValueOrDefault(x.UserId),
                // What the website may show: never a surname or a school.
                publicName = ReviewFirstName(x.UserName),
                x.Role, x.Stars, x.Comment, x.PublicComment, x.CanShare, x.ShareBasis, x.ExamName, x.Country, x.Status, x.RatedAtUtc,
                x.DecidedAtUtc, decidedBy = x.DecidedByName,
            }).ToList(),
        });
    }

    /// <summary>
    /// approve: shown on the website, with the admin's wording if they tidied it (what the person wrote is kept as it is).
    /// hide: not shown.
    /// </summary>
    public async Task<ApiResponse<object>> DecideReviewAsync(long adminId, long id, DecideEduReviewRequest r, CancellationToken ct)
    {
        var to = r.Decision switch { "approve" => EduReviewStatus.Approved, "hide" => EduReviewStatus.Hidden, _ => null };
        if (to is null) return Bad("Choose approve or hide");
        var x = await unitOfWork.Query<EduReview>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted && x.Status != EduReviewStatus.Skipped, ct);
        if (x is null) return NotFound("Review");
        if (to == EduReviewStatus.Approved && !x.CanShare) return Bad("They didn't agree to have this shared, so it stays private");
        if (to == EduReviewStatus.Approved && x.Comment is null) return Bad("They didn't write anything, so there's nothing to show");
        if (to == EduReviewStatus.Approved && r.RatedAtUtc is { } seen && seen.ToUniversalTime() != x.RatedAtUtc)
            return Bad("They've just changed this review. Refresh the page to read the new version first");
        var wording = Clip(r.PublicComment?.Replace("\r\n", "\n"), int.MaxValue);
        if (wording?.Length > ReviewCommentMax) return Bad($"Keep it to {ReviewCommentMax} characters");
        var admin = await AdminAsync(adminId, ct);
        x.Status = to;
        if (to == EduReviewStatus.Approved) x.PublicComment = wording == x.Comment?.Replace("\r\n", "\n") ? null : wording;
        x.DecidedAtUtc = x.DateUpdated = DateTime.UtcNow;
        x.DecidedByName = admin.FullName;
        x.UpdatedBy = admin.FullName;
        unitOfWork.Update(x);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { x.Id, x.Status }, to == EduReviewStatus.Approved ? "Approved for the website" : "Hidden");
    }

    public async Task<ApiResponse<object>> SaveReviewSettingsAsync(long adminId, EduReviewSettings s, CancellationToken ct)
    {
        var url = s.PublicReviewUrl?.Trim();
        if (!string.IsNullOrEmpty(url) && (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps))
            return Bad("The review link must be a full https:// address");
        var admin = await AdminAsync(adminId, ct);
        return Ok(new { settings = await edu.SaveReviewSettingsAsync(s, admin.FullName, ct) }, "Review settings saved");
    }
}
