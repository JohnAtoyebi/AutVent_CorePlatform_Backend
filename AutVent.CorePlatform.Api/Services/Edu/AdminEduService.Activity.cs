using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// The live activity feed on AutVent's Edu admin: what students, parents and tutors are doing, newest first.
/// Built from the Edu tables themselves (no separate event log), so it covers everything that has ever happened.
/// </summary>
public sealed partial class AdminEduService
{
    /// <summary>Feed filters: each maps to the event kinds it shows.</summary>
    private static readonly Dictionary<string, string[]> FeedGroups = new(StringComparer.OrdinalIgnoreCase)
    {
        ["people"] = ["signup", "parent", "tutor"],
        ["sittings"] = ["sitting"],
        // Only sittings in progress right now: the people behind the "Taking a test now" count.
        ["live"] = ["sitting"],
        ["payments"] = ["payment"],
        ["courses"] = ["question", "enrol", "certificate"],
    };

    /// <summary>An untimed sitting with no saved answer for this long is no longer counted as "taking a test now".</summary>
    private static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(20);

    public sealed record FeedEvent(string Id, DateTime At, string Kind, long? UserId, string Name, string Title, string? Detail, string Tone);

    /// <param name="group">people, sittings, live (taking a test now), payments, courses; anything else shows everything.</param>
    /// <param name="before">Cursor: only events strictly older than this (for "Load older").</param>
    /// <param name="after">Only events newer than this (for polling new events).</param>
    public async Task<ApiResponse<object>> ActivityAsync(string? group, long? userId, DateTime? before, DateTime? after, int take, CancellationToken ct)
    {
        take = Math.Clamp(take <= 0 ? 50 : take, 1, 200);
        var kinds = group is not null && FeedGroups.TryGetValue(group, out var k) ? k : FeedGroups.Values.SelectMany(x => x).ToArray();
        bool Want(string kind) => kinds.Contains(kind);
        var hi = before ?? DateTime.UtcNow.AddMinutes(5);
        var lo = after ?? DateTime.MinValue;
        var events = new List<FeedEvent>();

        if (Want("signup"))
        {
            var rows = await unitOfWork.Query<EduProfile>().Where(x => !x.IsDeleted && x.DateCreated < hi && x.DateCreated > lo && (userId == null || x.UserId == userId))
                .OrderByDescending(x => x.DateCreated).Take(take)
                .Select(x => new { x.Id, x.UserId, x.DateCreated, x.IsStudent, x.IsParent }).ToListAsync(ct);
            events.AddRange(rows.Select(x => new FeedEvent($"signup-{x.Id}", x.DateCreated, "signup", x.UserId, "",
                x.IsStudent && x.IsParent ? "joined as a student and parent" : x.IsParent ? "joined as a parent" : x.IsStudent ? "joined as a student" : "joined Edu",
                null, "info")));
        }

        if (Want("sitting"))
        {
            var sittingQuery = unitOfWork.Query<EduSession>()
                .Where(x => !x.IsDeleted && (x.SubmittedAtUtc ?? x.StartedAtUtc) < hi && (x.SubmittedAtUtc ?? x.StartedAtUtc) > lo && (userId == null || x.UserId == userId));
            if (string.Equals(group, "live", StringComparison.OrdinalIgnoreCase))
            {
                // Same rule as today.takingNow below, so the list matches the count.
                var liveNow = DateTime.UtcNow;
                var liveIdleCutoff = liveNow.Add(-IdleAfter);
                sittingQuery = sittingQuery.Where(x => x.Status == "InProgress"
                    && (x.DeadlineUtc == null ? (x.DateUpdated ?? x.StartedAtUtc) > liveIdleCutoff : x.DeadlineUtc > liveNow));
            }
            var rows = await sittingQuery
                .OrderByDescending(x => x.SubmittedAtUtc ?? x.StartedAtUtc).Take(take)
                .Select(x => new { x.Id, x.UserId, x.Mode, x.Title, x.Status, x.Score, x.QuestionCount, x.StartedAtUtc, x.SubmittedAtUtc, x.DeadlineUtc, x.TimeRanOut, x.DateUpdated })
                .ToListAsync(ct);
            var now = DateTime.UtcNow;
            foreach (var x in rows)
            {
                var what = x.Mode switch { "Mock" => "mock exam", "Course" => "course practice set", _ => "practice" };
                if (x.Status == "Submitted")
                {
                    var pct = x.QuestionCount == 0 ? 0 : (int)Math.Round(100.0 * x.Score / x.QuestionCount);
                    var mins = x.SubmittedAtUtc is { } s ? (int)Math.Max(1, Math.Round((s - x.StartedAtUtc).TotalMinutes)) : 0;
                    events.Add(new FeedEvent($"sitting-{x.Id}", x.SubmittedAtUtc ?? x.StartedAtUtc, "sitting", x.UserId, "",
                        $"scored {x.Score}/{x.QuestionCount} ({pct}%) in a {what}",
                        $"{x.Title} · {mins} min{(mins == 1 ? "" : "s")}{(x.TimeRanOut ? " · time ran out" : "")}",
                        pct >= 70 ? "good" : pct >= 50 ? "info" : "warn"));
                }
                else
                {
                    // Timed: live until the deadline. Untimed: live while answers were saved in the last 20 minutes.
                    var live = x.DeadlineUtc is null ? (x.DateUpdated ?? x.StartedAtUtc) > now.Add(-IdleAfter) : x.DeadlineUtc > now;
                    events.Add(new FeedEvent($"sitting-{x.Id}", x.StartedAtUtc, "sitting", x.UserId, "",
                        live ? $"is taking a {what} now" : $"started a {what} and hasn't submitted",
                        $"{x.Title} · {x.QuestionCount} questions", live ? "live" : "muted"));
                }
            }
        }

        if (Want("payment"))
        {
            var rows = await unitOfWork.Query<EduPayment>()
                .Where(x => !x.IsDeleted && (x.PaidAtUtc ?? x.DateCreated) < hi && (x.PaidAtUtc ?? x.DateCreated) > lo && (userId == null || x.UserId == userId))
                .OrderByDescending(x => x.PaidAtUtc ?? x.DateCreated).Take(take)
                .Select(x => new { x.Id, x.UserId, x.PlanName, x.Amount, x.Days, x.Status, x.IsGrant, x.PaidAtUtc, x.DateCreated, x.Reference, x.Method }).ToListAsync(ct);
            events.AddRange(rows.Select(x => new FeedEvent($"payment-{x.Id}", x.PaidAtUtc ?? x.DateCreated, "payment", x.UserId, "",
                x.Status == "Voided" ? $"{(x.IsGrant ? "grant of" : "payment for")} {x.PlanName} was voided"
                    : x.IsGrant ? $"was given {x.PlanName} by AutVent"
                    : x.Status == "Paid" ? $"paid ₦{x.Amount:N0} for {x.PlanName}{(x.Method != null ? " (recorded by AutVent)" : "")}"
                    : x.Status == "Failed" ? $"payment for {x.PlanName} failed" : $"started checkout for {x.PlanName}",
                $"{x.Days} days · {x.Reference}",
                x.IsGrant ? "info" : x.Status == "Paid" ? "good" : x.Status == "Failed" ? "bad" : "muted")));
        }

        if (Want("tutor"))
        {
            var applied = await unitOfWork.Query<EduTutor>().Where(x => !x.IsDeleted && x.DateCreated < hi && x.DateCreated > lo && (userId == null || x.UserId == userId))
                .OrderByDescending(x => x.DateCreated).Take(take).Select(x => new { x.Id, x.UserId, x.DateCreated, x.Status }).ToListAsync(ct);
            events.AddRange(applied.Select(x => new FeedEvent($"tutor-{x.Id}", x.DateCreated, "tutor", x.UserId, "", "applied to be a tutor",
                x.Status == EduTutorStatus.Applied ? "Waiting for a decision" : $"Now {x.Status.ToLowerInvariant()}", x.Status == EduTutorStatus.Applied ? "warn" : "info")));
            var approved = await unitOfWork.Query<EduTutor>()
                .Where(x => !x.IsDeleted && x.ApprovedAtUtc != null && x.ApprovedAtUtc < hi && x.ApprovedAtUtc > lo && (userId == null || x.UserId == userId))
                .OrderByDescending(x => x.ApprovedAtUtc).Take(take).Select(x => new { x.Id, x.UserId, x.ApprovedAtUtc }).ToListAsync(ct);
            events.AddRange(approved.Select(x => new FeedEvent($"tutor-ok-{x.Id}", x.ApprovedAtUtc!.Value, "tutor", x.UserId, "", "was approved as a tutor", null, "good")));
        }

        if (Want("parent"))
        {
            var rows = await unitOfWork.Query<EduParentLink>()
                .Where(x => !x.IsDeleted && x.DateCreated < hi && x.DateCreated > lo && (userId == null || x.ParentUserId == userId || x.StudentUserId == userId))
                .OrderByDescending(x => x.DateCreated).Take(take).Select(x => new { x.Id, x.ParentUserId, x.StudentUserId, x.DateCreated }).ToListAsync(ct);
            var kids = await NamesAsync(rows.Select(x => x.StudentUserId), ct);
            events.AddRange(rows.Select(x => new FeedEvent($"parent-{x.Id}", x.DateCreated, "parent", x.ParentUserId, "",
                $"is now following {kids.GetValueOrDefault(x.StudentUserId, "a student")}", null, "info")));
        }

        if (Want("question"))
        {
            // Bulk uploads arrive as hundreds of rows at once: one event per author per minute.
            var rows = await unitOfWork.Query<EduQuestion>()
                .Where(x => !x.IsDeleted && x.AuthorKind == "Tutor" && x.DateCreated < hi && x.DateCreated > lo && (userId == null || x.AuthorUserId == userId))
                .OrderByDescending(x => x.DateCreated).Take(take * 20)
                .Select(x => new { x.Id, x.AuthorUserId, x.DateCreated, x.CourseId, x.Status, x.CreatedBy }).ToListAsync(ct);
            events.AddRange(rows.GroupBy(x => new { x.AuthorUserId, ByAutVent = x.CreatedBy != x.AuthorUserId.ToString(), Minute = new DateTime(x.DateCreated.Ticks - x.DateCreated.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc) })
                .Select(g =>
                {
                    var n = g.Count();
                    var pending = g.Count(x => x.Status == EduQuestionStatus.Pending && x.CourseId == null);
                    var forCourse = g.All(x => x.CourseId != null);
                    return new FeedEvent($"question-{g.Max(x => x.Id)}", g.Max(x => x.DateCreated), "question", g.Key.AuthorUserId, "",
                        g.Key.ByAutVent ? $"had {n} question{(n == 1 ? "" : "s")} added to a course by AutVent"
                        : n == 1 ? (forCourse ? "added a question to a course" : "submitted a question") : (forCourse ? $"added {n} questions to a course" : $"submitted {n} questions"),
                        pending > 0 ? $"{pending} waiting for review" : null, pending > 0 ? "warn" : "info");
                }));
        }

        if (Want("enrol"))
        {
            var rows = await unitOfWork.Query<EduEnrollment>().Where(x => !x.IsDeleted && x.JoinedAtUtc < hi && x.JoinedAtUtc > lo && (userId == null || x.UserId == userId))
                .Join(unitOfWork.Query<EduCourse>(), e => e.CourseId, c => c.Id, (e, c) => new { e.Id, e.UserId, e.JoinedAtUtc, c.Title })
                .OrderByDescending(x => x.JoinedAtUtc).Take(take).ToListAsync(ct);
            events.AddRange(rows.Select(x => new FeedEvent($"enrol-{x.Id}", x.JoinedAtUtc, "enrol", x.UserId, "", "joined a course", x.Title, "info")));
        }

        if (Want("certificate"))
        {
            var rows = await unitOfWork.Query<EduCertificate>().Where(x => !x.IsDeleted && x.IssuedAtUtc < hi && x.IssuedAtUtc > lo && (userId == null || x.UserId == userId))
                .OrderByDescending(x => x.IssuedAtUtc).Take(take)
                .Select(x => new { x.Id, x.UserId, x.IssuedAtUtc, x.CourseTitle, x.TutorName, x.ScorePercent, x.Code, x.RevokedAtUtc }).ToListAsync(ct);
            events.AddRange(rows.Select(x => new FeedEvent($"certificate-{x.Id}", x.IssuedAtUtc, "certificate", x.UserId, "",
                $"earned a certificate ({x.ScorePercent}%)", $"{x.CourseTitle} · from {x.TutorName} · {x.Code}{(x.RevokedAtUtc is null ? "" : " · revoked")}",
                x.RevokedAtUtc is null ? "good" : "bad")));
        }

        var page = events.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(take).ToList();
        var names = await NamesAsync(page.Where(x => x.UserId is not null).Select(x => x.UserId!.Value), ct);
        page = page.Select(x => x with { Name = x.UserId is { } id ? names.GetValueOrDefault(id, "Someone") : "Someone" }).ToList();

        var since = DayStartUtc();
        var nowUtc = DateTime.UtcNow;
        var idleCutoff = nowUtc.Add(-IdleAfter);
        var sessions = unitOfWork.Query<EduSession>().Where(x => !x.IsDeleted);
        var today = new
        {
            takingNow = await sessions.CountAsync(x => x.Status == "InProgress" && (x.DeadlineUtc == null ? (x.DateUpdated ?? x.StartedAtUtc) > idleCutoff : x.DeadlineUtc > nowUtc), ct),
            activeStudents = await sessions.Where(x => x.StartedAtUtc >= since).Select(x => x.UserId).Distinct().CountAsync(ct),
            sittings = await sessions.CountAsync(x => x.StartedAtUtc >= since, ct),
            signups = await unitOfWork.Query<EduProfile>().CountAsync(x => !x.IsDeleted && x.DateCreated >= since, ct),
            revenue = await unitOfWork.Query<EduPayment>().Where(x => !x.IsDeleted && !x.IsGrant && x.Status == "Paid" && x.PaidAtUtc >= since).SumAsync(x => x.Amount, ct),
        };

        return Ok(new
        {
            events = page.Select(x => new { x.Id, at = x.At, x.Kind, x.UserId, x.Name, x.Title, x.Detail, x.Tone }).ToList(),
            // Pass as "before" to load the next (older) page; null when there's nothing older.
            older = page.Count == take ? page[^1].At : (DateTime?)null,
            today,
            serverTime = nowUtc,
        });
    }

    private async Task<Dictionary<long, string>> NamesAsync(IEnumerable<long> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await unitOfWork.Query<User>().Where(x => list.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
    }
}
