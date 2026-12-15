using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>PlatformSetting "edu-reviews".</summary>
public sealed class EduReviewSettings
{
    /// <summary>Ask people to rate Edu. Off stops the question; ratings already given stay.</summary>
    public bool Ask { get; set; } = true;
    /// <summary>
    /// Where to leave a public review (e.g. AutVent's Google page). Offered to everyone who rates, whatever they gave:
    /// Google doesn't allow sending only happy people. Empty hides it.
    /// </summary>
    public string? PublicReviewUrl { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>Rating Edu: who is asked and when, and what they say. The admin side is in AdminEduService.Reviews.</summary>
public sealed partial class EduService
{
    public const string ReviewSettingsKey = "edu-reviews";
    /// <summary>After "Not now", how long before asking again.</summary>
    public const int ReviewAskAgainDays = 60;
    /// <summary>Finished practices before a student who hasn't sat a mock is asked.</summary>
    private const int ReviewAfterPractices = 3;
    private const int ReviewsPageSize = 12;
    internal const int ReviewCommentMax = 1000;

    public async Task<ApiResponse<object>> ReviewPromptAsync(long userId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var settings = await GetReviewSettingsAsync(ct);
        var mine = await unitOfWork.Query<EduReview>().AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        var rated = mine is not null && mine.Status != EduReviewStatus.Skipped;
        var role = rated ? mine!.Role : await ReviewRoleAsync(ctx!, ct);
        var due = !rated && (mine is null || mine.SkippedAtUtc < DateTime.UtcNow.AddDays(-ReviewAskAgainDays));
        return Ok(new
        {
            // ask: show the question. role: who they'd rate as, null when they haven't used Edu enough yet.
            // mine: the rating they gave, to see and change on the Account page.
            ask = settings.Ask && due && role is not null,
            role,
            mine = !rated ? null : new
            {
                mine!.Stars, mine.Comment, mine.CanShare, mine.ShareBasis, mine.RatedAtUtc,
                onWebsite = mine.Status == EduReviewStatus.Approved && mine.CanShare && mine.Comment is not null,
            },
        });
    }

    /// <summary>
    /// Rates Edu, or changes the rating they gave. A change goes back to New with the website wording cleared, so nothing
    /// is shown that an admin hasn't read.
    /// </summary>
    public async Task<ApiResponse<object>> RateAsync(long userId, RateEduRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (r.Stars is < 1 or > 5) return Bad("Pick from 1 to 5 stars");
        if (r.Comment?.Trim().Length > ReviewCommentMax) return Bad($"Keep it to {ReviewCommentMax} characters");
        var mine = await unitOfWork.Query<EduReview>().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        var rated = mine is not null && mine.Status != EduReviewStatus.Skipped;
        var role = rated ? mine!.Role : await ReviewRoleAsync(ctx!, ct);
        if (role is null) return Bad("Use AutVent Edu a little more first, then tell us what you think");
        // We don't hold anyone's age, so a student who lets us share says whether they're 18 or a parent agreed.
        if (r.CanShare && role == "Student" && r.ShareBasis is not ("Adult" or "ParentAgreed"))
            return Bad("Tell us if you're 18 or older, or if your parent or guardian agrees");

        var comment = Clip(r.Comment, ReviewCommentMax);
        var basis = !r.CanShare ? null : role == "Student" ? r.ShareBasis : "Adult";
        var link = (await GetReviewSettingsAsync(ct)).PublicReviewUrl;
        // Saved without changing anything: keep the admin's decision.
        if (rated && mine!.Stars == r.Stars && mine.Comment == comment && mine.CanShare == r.CanShare && mine.ShareBasis == basis)
            return Ok(new { publicReviewUrl = link }, "Thank you");

        var now = DateTime.UtcNow;
        var isNew = mine is null;
        mine ??= new EduReview { UserId = userId, IsActive = true, CreatedBy = userId.ToString(), DateCreated = now };
        mine.UserName = ctx!.User.FullName;
        mine.Role = role;
        mine.Stars = r.Stars;
        mine.Comment = comment;
        mine.PublicComment = null;
        mine.CanShare = r.CanShare;
        mine.ShareBasis = basis;
        mine.ExamName = role == "Student" ? await FirstExamAsync(ctx.Profile, ct) : null;
        mine.Country = (role == "Tutor" ? ctx.Tutor?.Country : ctx.Profile?.Country) ?? "NG";
        mine.Status = EduReviewStatus.New;
        mine.RatedAtUtc = now;
        mine.DateUpdated = now;
        if (isNew) await unitOfWork.CreateAsync(mine, ct); else unitOfWork.Update(mine);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { publicReviewUrl = link }, "Thank you");
    }

    public async Task<ApiResponse<object>> SkipReviewAsync(long userId, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var mine = await unitOfWork.Query<EduReview>().FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (mine is not null && mine.Status != EduReviewStatus.Skipped) return Ok(new { skipped = false });
        var now = DateTime.UtcNow;
        if (mine is null)
        {
            await unitOfWork.CreateAsync(new EduReview
            {
                UserId = userId, UserName = ctx!.User.FullName, Role = await ReviewRoleAsync(ctx, ct) ?? "Student",
                Status = EduReviewStatus.Skipped, SkippedAtUtc = now,
                IsActive = true, CreatedBy = userId.ToString(), DateCreated = now,
            }, ct);
        }
        else
        {
            mine.SkippedAtUtc = now;
            mine.DateUpdated = now;
            unitOfWork.Update(mine);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { skipped = true });
    }

    /// <summary>
    /// What the website shows: approved reviews, newest first, from people who agreed to share. First name, exam and
    /// country only.
    /// </summary>
    public async Task<ApiResponse<object>> PublicReviewsAsync(int page, CancellationToken ct)
    {
        var approved = unitOfWork.Query<EduReview>().AsNoTracking()
            .Where(x => !x.IsDeleted && x.Status == EduReviewStatus.Approved && x.CanShare && x.Comment != null);
        var total = await approved.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)ReviewsPageSize));
        page = Math.Clamp(page, 1, pages);
        var rows = await approved.OrderByDescending(x => x.RatedAtUtc).ThenByDescending(x => x.Id)
            .Skip((page - 1) * ReviewsPageSize).Take(ReviewsPageSize).ToListAsync(ct);
        return Ok(new
        {
            reviews = rows.Select(x => new
            {
                x.Id, name = ReviewFirstName(x.UserName), x.Role, x.Stars, text = x.PublicComment ?? x.Comment,
                x.ExamName, x.Country,
            }).ToList(),
            paging = new { page, pageSize = ReviewsPageSize, total, pages },
        });
    }

    /// <summary>The only part of a name the website may show.</summary>
    internal static string ReviewFirstName(string name) => name.Trim().Split(' ')[0];

    /// <summary>
    /// Student, Parent or Tutor once they've had enough of Edu to have a view, otherwise null: a student after a mock or
    /// their third practice, a parent after their first weekly summary, a tutor once someone joins a course of theirs.
    /// </summary>
    private async Task<string?> ReviewRoleAsync(EduCtx ctx, CancellationToken ct)
    {
        var userId = ctx.User.Id;
        if (ctx.Profile?.IsStudent == true)
        {
            var done = unitOfWork.Query<EduSession>().Where(x => x.UserId == userId && !x.IsDeleted && x.Status == "Submitted");
            if (await done.AnyAsync(x => x.Mode == "Mock", ct)
                || await done.CountAsync(x => x.Mode == "Practice", ct) >= ReviewAfterPractices) return "Student";
        }
        // The summary is marked sent even for a parent who follows nobody, so check there was a child to report on.
        if (ctx.Profile is { IsParent: true, WeeklySummarySentAtUtc: { } sentAt }
            && await unitOfWork.Query<EduParentLink>().AnyAsync(x => x.ParentUserId == userId && !x.IsDeleted && x.DateCreated <= sentAt, ct))
            return "Parent";
        if (ctx.Tutor?.Status == EduTutorStatus.Approved)
        {
            var courses = unitOfWork.Query<EduCourse>().Where(x => x.TutorUserId == userId && !x.IsDeleted).Select(x => x.Id);
            if (await unitOfWork.Query<EduEnrollment>().AnyAsync(x => courses.Contains(x.CourseId) && !x.IsDeleted, ct)) return "Tutor";
        }
        return null;
    }

    private async Task<string?> FirstExamAsync(EduProfile? p, CancellationToken ct)
    {
        var ids = Read<List<long>>(p?.TargetExamIdsJson) ?? [];
        return ids.Count == 0 ? null
            : await unitOfWork.Query<EduExam>().Where(x => ids.Contains(x.Id) && !x.IsDeleted)
                .OrderBy(x => x.SortOrder).ThenBy(x => x.Id).Select(x => x.Name).FirstOrDefaultAsync(ct);
    }

    public async Task<EduReviewSettings> GetReviewSettingsAsync(CancellationToken ct)
    {
        var row = await unitOfWork.Query<PlatformSetting>().AsNoTracking().FirstOrDefaultAsync(x => x.Key == ReviewSettingsKey && !x.IsDeleted, ct);
        return Read<EduReviewSettings>(row?.ValueJson) ?? new EduReviewSettings();
    }

    public async Task<EduReviewSettings> SaveReviewSettingsAsync(EduReviewSettings s, string actor, CancellationToken ct)
    {
        var saved = new EduReviewSettings { Ask = s.Ask, PublicReviewUrl = Clip(s.PublicReviewUrl, 500), UpdatedAt = DateTime.UtcNow, UpdatedBy = actor };
        var row = await unitOfWork.Query<PlatformSetting>().FirstOrDefaultAsync(x => x.Key == ReviewSettingsKey, ct);
        if (row is null)
        {
            await unitOfWork.CreateAsync(new PlatformSetting
            {
                Key = ReviewSettingsKey, ValueJson = Write(saved), IsActive = true, CreatedBy = actor, DateCreated = DateTime.UtcNow
            }, ct);
        }
        else
        {
            row.ValueJson = Write(saved);
            row.IsDeleted = false;
            row.DateUpdated = DateTime.UtcNow;
            row.UpdatedBy = actor;
            unitOfWork.Update(row);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return saved;
    }
}
