using System.Globalization;
using System.Net;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// Edu's emails after sign-up: results when a mock exam or course test is finished (to the student and
/// the parents who follow them), a weekly summary for parents, and the tutor application decision.
/// Students and parents each turn their own emails on or off; every email links to a page that
/// turns that kind off without signing in.
/// </summary>
public sealed partial class EduService
{
    /// <summary>The kinds of email a person can turn off.</summary>
    public static class EmailKinds
    {
        public const string Results = "results";
        public const string ChildResults = "child";
        public const string Weekly = "weekly";
        /// <summary>News and invitations from AutVent (broadcasts).</summary>
        public const string News = "news";
    }

    private static readonly TimeSpan Wat = TimeSpan.FromHours(1);

    // ---------------------------------------------------------------- settings

    internal static object EmailSettings(EduProfile p) =>
        new { results = p.EmailResults, childResults = p.EmailChildResults, weeklySummary = p.EmailWeeklySummary, news = p.EmailNews };

    public async Task<ApiResponse<object>> SaveEmailSettingsAsync(long userId, SaveEduEmailSettingsRequest r, CancellationToken ct)
    {
        var p = await unitOfWork.Query<EduProfile>().FirstOrDefaultAsync(x => x.UserId == userId && !x.IsDeleted, ct);
        if (p is null) return Bad("Set up AutVent Edu first");
        if (r.Results is { } a) p.EmailResults = a;
        if (r.ChildResults is { } b) p.EmailChildResults = b;
        if (r.WeeklySummary is { } c) p.EmailWeeklySummary = c;
        if (r.News is { } d) p.EmailNews = d;
        p.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(p);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(EmailSettings(p), "Email settings saved");
    }

    /// <summary>From the link in an email: turns one kind of email off (or back on) without signing in.</summary>
    public async Task<ApiResponse<object>> SetEmailByTokenAsync(SetEduEmailByTokenRequest r, CancellationToken ct)
    {
        var token = (r.Token ?? "").Trim();
        if (token.Length < 16) return Bad("This link isn't complete. Open it again from the email.");
        var p = await unitOfWork.Query<EduProfile>().FirstOrDefaultAsync(x => x.EmailToken == token && !x.IsDeleted, ct);
        if (p is null) return Fail(StatusCodes.Status404NotFound, "This link has expired. Change your emails from Account in AutVent Edu.", "NotFound");
        var on = r.On ?? false;
        switch ((r.Kind ?? "").Trim().ToLowerInvariant())
        {
            case EmailKinds.Results: p.EmailResults = on; break;
            case EmailKinds.ChildResults: p.EmailChildResults = on; break;
            case EmailKinds.Weekly: p.EmailWeeklySummary = on; break;
            case EmailKinds.News: p.EmailNews = on; break;
            default: return Bad("Choose which emails to change");
        }
        p.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(p);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { kind = r.Kind, on, settings = EmailSettings(p) }, on ? "Turned back on" : "Turned off");
    }

    private async Task<string> EmailTokenAsync(EduProfile p, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(p.EmailToken)) return p.EmailToken;
        string token;
        do token = RandomCode(28);
        while (await unitOfWork.Query<EduProfile>().AnyAsync(x => x.EmailToken == token, ct));
        p.EmailToken = token;
        unitOfWork.Update(p);
        await unitOfWork.SaveChangesAsync(ct);
        return token;
    }

    private string Footer(string why, string? token, string kind)
    {
        var account = EduBase() + "/account";
        var stop = token is null ? null : $"{EduBase()}/emails?token={Uri.EscapeDataString(token)}&stop={kind}";
        return Enc(why) + "<br />"
            + (stop is null ? "" : $"<a href=\"{Enc(stop)}\" style=\"color:#17142B;font-weight:700\">Stop these emails</a> &middot; ")
            + $"<a href=\"{Enc(account)}\" style=\"color:#17142B;font-weight:700\">Email settings</a>";
    }

    private static string Enc(string s) => WebUtility.HtmlEncode(s);
    private static string First(string? name) => string.IsNullOrWhiteSpace(name) ? "Your child" : name.Trim().Split(' ')[0];

    private void Queue(Common.Email.EmailMessage message, long userId)
    {
        try { emailQueue.Enqueue(message); }
        catch (Exception ex) { logger.LogWarning(ex, "Edu email {Kind} for user {UserId} could not be queued.", message.Kind, userId); }
    }

    // ---------------------------------------------------------------- results

    /// <summary>
    /// After a mock exam or course test is marked: the student, if they want it, and each parent who follows
    /// them and wants it. Practice sessions don't send anything; they'd be one email per sitting.
    /// </summary>
    private async Task QueueResultEmailsAsync(EduCtx ctx, EduSession s, CancellationToken ct)
    {
        if (s.Mode is not ("Mock" or "Course")) return;
        try
        {
            var pct = Percent(s.Score, s.QuestionCount);
            // Students think of JAMB out of 400, so that's the score for a full JAMB mock.
            var jamb = JambScore(s.Mode, s.ExamId, s.BreakdownJson, await JambIdsAsync(ct));
            var scored = jamb is { } j ? $"{j}/400" : $"{pct}%";
            var practiceOnly = jamb is null ? "" : " The score out of 400 is a practice score, not a prediction of the real exam.";
            var kindLabel = s.Mode == "Mock" ? "Mock exam" : "Course test";
            var bars = SubjectBarsHtml(Read<List<SubjectScore>>(s.BreakdownJson) ?? []);
            var late = s.TimeRanOut ? " Time ran out, so it was handed in automatically." : "";

            if (ctx.Profile is { EmailResults: true, IsSuspended: false } me && !string.IsNullOrWhiteSpace(ctx.User.EmailAddress))
            {
                var token = await EmailTokenAsync(me, ct);
                Queue(EmailTemplates.EduNotice(
                    ctx.User.EmailAddress, ctx.User.FullName,
                    subject: $"Your result: {scored} in {s.Title}",
                    eyebrow: $"{kindLabel} result",
                    heading: $"You scored {scored}",
                    intro: $"{s.Title}: {s.Score} of {s.QuestionCount} right.{late} Every answer is explained, so go through the ones you missed.{practiceOnly}",
                    bodyHtml: bars,
                    ctaLabel: "See every answer", ctaLink: $"{EduBase()}/session/{s.Id}",
                    footerHtml: Footer("You're getting this because you finished a test on AutVent Edu.", token, EmailKinds.Results),
                    kind: "edu-result", options: emailOptions), ctx.UserId);
            }

            var parentIds = await unitOfWork.Query<EduParentLink>()
                .Where(x => x.StudentUserId == ctx.UserId && !x.IsDeleted).Select(x => x.ParentUserId).Distinct().ToListAsync(ct);
            if (parentIds.Count == 0) return;
            var parents = await unitOfWork.Query<EduProfile>()
                .Where(x => parentIds.Contains(x.UserId) && !x.IsDeleted && x.IsParent && x.EmailChildResults && !x.IsSuspended)
                .Join(unitOfWork.Query<User>().Where(u => !u.IsDeleted), p => p.UserId, u => u.Id, (p, u) => new { p, u.EmailAddress, u.FullName })
                .ToListAsync(ct);
            var child = First(ctx.User.FullName);
            foreach (var x in parents)
            {
                if (string.IsNullOrWhiteSpace(x.EmailAddress)) continue;
                var token = await EmailTokenAsync(x.p, ct);
                Queue(EmailTemplates.EduNotice(
                    x.EmailAddress, x.FullName,
                    subject: $"{child} scored {scored} in {s.Title}",
                    eyebrow: $"{child}'s {kindLabel.ToLowerInvariant()}",
                    heading: $"{child} scored {scored}",
                    intro: $"{child} finished {s.Title} and got {s.Score} of {s.QuestionCount} right.{late}{practiceOnly}",
                    bodyHtml: bars,
                    ctaLabel: $"See {child}'s progress", ctaLink: $"{EduBase()}/parent",
                    footerHtml: Footer($"You're getting this because you follow {child}'s scores on AutVent Edu.", token, EmailKinds.ChildResults),
                    kind: "edu-child-result", options: emailOptions), x.p.UserId);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Result emails for Edu session {SessionId} could not be queued.", s.Id);
        }
    }

    private static string SubjectBarsHtml(IReadOnlyCollection<SubjectScore> subjects)
    {
        if (subjects.Count == 0) return "";
        var rows = subjects.OrderBy(x => x.Name).Select(x =>
        {
            var p = Percent(x.Score, x.Total);
            var color = p >= 70 ? "#0E9F6E" : p >= 50 ? "#E0A800" : "#FF6F4D";
            return "<tr><td style=\"padding:8px 0 2px 0;font-family:'Manrope', Arial, Helvetica, sans-serif;font-size:14px;font-weight:700;color:#17142B\">"
                + Enc(x.Name) + $"</td><td align=\"right\" style=\"padding:8px 0 2px 0;font-family:'Manrope', Arial, Helvetica, sans-serif;font-size:14px;font-weight:700;color:#17142B\">{x.Score}/{x.Total}</td></tr>"
                + "<tr><td colspan=\"2\" style=\"padding:0 0 6px 0\"><div style=\"height:8px;border-radius:4px;background:#F1EDE3\">"
                + $"<div style=\"height:8px;width:{Math.Max(p, 2)}%;border-radius:4px;background:{color}\"></div></div></td></tr>";
        });
        return "<table width=\"100%\" border=\"0\" cellpadding=\"0\" cellspacing=\"0\" role=\"presentation\" style=\"margin-top:6px\"><tbody>"
            + string.Concat(rows) + "</tbody></table>";
    }

    // ---------------------------------------------------------------- weekly summary

    /// <summary>
    /// Monday from 8am WAT: each parent who wants it gets a summary of each child's last 7 days.
    /// WeeklySummarySentAtUtc makes this safe to run again, so a restart never double-sends.
    /// </summary>
    public async Task<int> SendWeeklySummariesAsync(DateTime nowUtc, CancellationToken ct)
    {
        var wat = nowUtc + Wat;
        var monday = wat.Date.AddDays(-(((int)wat.DayOfWeek + 6) % 7)).AddHours(8);
        if (wat < monday) monday = monday.AddDays(-7);
        var dueUtc = monday - Wat;           // this week's send time, in UTC
        var fromUtc = dueUtc.AddDays(-7);

        var parents = await unitOfWork.Query<EduProfile>()
            .Where(x => !x.IsDeleted && x.IsParent && x.EmailWeeklySummary && !x.IsSuspended
                        && (x.WeeklySummarySentAtUtc == null || x.WeeklySummarySentAtUtc < dueUtc)
                        && x.DateCreated < dueUtc)
            .Take(200).ToListAsync(ct);
        var sent = 0;
        foreach (var p in parents)
        {
            var childIds = await unitOfWork.Query<EduParentLink>()
                .Where(x => x.ParentUserId == p.UserId && !x.IsDeleted).Select(x => x.StudentUserId).Distinct().ToListAsync(ct);
            var user = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == p.UserId && !x.IsDeleted, ct);
            p.WeeklySummarySentAtUtc = nowUtc;
            unitOfWork.Update(p);
            await unitOfWork.SaveChangesAsync(ct);
            if (childIds.Count == 0 || user is null || string.IsNullOrWhiteSpace(user.EmailAddress)) continue;

            var children = await unitOfWork.Query<User>().Where(x => childIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
            var sessions = await unitOfWork.Query<EduSession>()
                .Where(x => childIds.Contains(x.UserId) && !x.IsDeleted && x.Status == "Submitted" && x.SubmittedAtUtc >= fromUtc && x.SubmittedAtUtc < dueUtc)
                .Select(x => new { x.UserId, x.Mode, x.Score, x.QuestionCount, x.SubmittedAtUtc, x.BreakdownJson })
                .ToListAsync(ct);

            var blocks = childIds.Where(children.ContainsKey).Select(id =>
            {
                var mine = sessions.Where(x => x.UserId == id).ToList();
                var name = First(children[id]);
                if (mine.Count == 0)
                    return ChildBlock(name, [$"{name} didn't practise this week. A short practice most days makes the biggest difference."]);
                var answered = mine.Sum(x => x.QuestionCount);
                var right = mine.Sum(x => x.Score);
                var days = mine.Select(x => (x.SubmittedAtUtc!.Value + Wat).Date).Distinct().Count();
                var mocks = mine.Where(x => x.Mode == "Mock").ToList();
                var subjects = mine.SelectMany(x => Read<List<SubjectScore>>(x.BreakdownJson) ?? [])
                    .GroupBy(x => x.Name).Select(g => new { Name = g.Key, Score = g.Sum(x => x.Score), Total = g.Sum(x => x.Total) })
                    .Where(x => x.Total >= 3).OrderByDescending(x => Percent(x.Score, x.Total)).ToList();
                var lines = new List<string>
                {
                    $"Practised on {days} day{(days == 1 ? "" : "s")} and answered {answered:N0} question{(answered == 1 ? "" : "s")}, {Percent(right, answered)}% right.",
                };
                if (mocks.Count > 0)
                    lines.Add($"{mocks.Count} mock exam{(mocks.Count == 1 ? "" : "s")}, best score {mocks.Max(x => Percent(x.Score, x.QuestionCount))}%.");
                if (subjects.Count > 1)
                    lines.Add($"Strongest: {subjects[0].Name} ({Percent(subjects[0].Score, subjects[0].Total)}%). Needs more practice: {subjects[^1].Name} ({Percent(subjects[^1].Score, subjects[^1].Total)}%).");
                else if (subjects.Count == 1)
                    lines.Add($"{subjects[0].Name}: {Percent(subjects[0].Score, subjects[0].Total)}%.");
                return ChildBlock(name, lines);
            }).ToList();
            if (blocks.Count == 0) continue;

            var names = childIds.Where(children.ContainsKey).Select(id => First(children[id])).ToList();
            var who = names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
            var token = await EmailTokenAsync(p, ct);
            var range = $"{(fromUtc + Wat).ToString("d MMM", CultureInfo.InvariantCulture)} to {(dueUtc + Wat).AddDays(-1).ToString("d MMM", CultureInfo.InvariantCulture)}";
            Queue(EmailTemplates.EduNotice(
                user.EmailAddress, user.FullName,
                subject: $"{who}'s week on AutVent Edu",
                eyebrow: "Weekly summary",
                heading: $"{who}'s week",
                intro: $"Here's how {who} got on from {range}.",
                bodyHtml: string.Concat(blocks),
                ctaLabel: "See full progress", ctaLink: $"{EduBase()}/parent",
                footerHtml: Footer("You're getting this weekly summary because you follow a student on AutVent Edu.", token, EmailKinds.Weekly),
                kind: "edu-weekly", options: emailOptions), p.UserId);
            sent++;
        }
        return sent;
    }

    private static string ChildBlock(string name, IEnumerable<string> lines) =>
        "<div style=\"margin:10px 0 14px 0;padding:16px 18px;border-radius:18px;background:#FFF8EC\">"
        + "<p style=\"margin:0 0 6px 0;font-family:'Syne', Arial, Helvetica, sans-serif;font-size:17px;font-weight:800;color:#17142B\">" + Enc(name) + "</p>"
        + string.Concat(lines.Select(l => "<p style=\"margin:4px 0;font-family:'Manrope', Arial, Helvetica, sans-serif;font-size:15px;line-height:23px;color:#17142B\">" + Enc(l) + "</p>"))
        + "</div>";

    /// <summary>Why AutVent turned an application down, set as a short signed letter. Keeps the line breaks AutVent typed.</summary>
    private static string ReviewLetter(string note) =>
        "<div style=\"margin:6px 0 14px 0;padding:24px 24px 20px 24px;border-radius:20px;background:#FFF8EC\">"
        + "<p style=\"margin:0;font-family:'Syne', Arial, Helvetica, sans-serif;font-size:18px;line-height:28px;font-weight:700;color:#17142B\">"
        + Enc(note.Trim()).Replace("\r", "").Replace("\n", "<br />") + "</p>"
        + "<p style=\"margin:18px 0 0 0;padding-top:14px;border-top:1px solid #E8E1D1;font-family:'Manrope', Arial, Helvetica, sans-serif;font-size:14px;line-height:20px;color:#5B5873\"><strong style=\"color:#17142B\">Tutor review</strong><br />AutVent Edu</p>"
        + "</div>";

    // ---------------------------------------------------------------- certificates

    /// <summary>Tells a student their tutor issued them a certificate. Follows their "My results and certificates" switch.</summary>
    private async Task QueueCertificateEmailAsync(EduCertificate cert, User student, CancellationToken ct)
    {
        try
        {
            if (student.IsDeleted || string.IsNullOrWhiteSpace(student.EmailAddress)) return;
            var profile = await unitOfWork.Query<EduProfile>().FirstOrDefaultAsync(x => x.UserId == student.Id && !x.IsDeleted, ct);
            if (profile is not { EmailResults: true, IsSuspended: false }) return;
            var token = await EmailTokenAsync(profile, ct);
            Queue(EmailTemplates.EduNotice(
                student.EmailAddress, student.FullName,
                subject: $"You've earned a certificate: {cert.CourseTitle}",
                eyebrow: "Certificate", heading: "You've earned a certificate",
                intro: $"{cert.TutorName} has given you a certificate for {cert.CourseTitle}. Your course average was {cert.ScorePercent}%. You can download it as a PDF or an image, or share the link.",
                bodyHtml: (string.IsNullOrWhiteSpace(cert.Note) ? "" : ChildBlock($"Note from {cert.TutorName}", [cert.Note!]))
                    + ChildBlock("Certificate ID", [$"{cert.Code}. Anyone can use it to check that your certificate is genuine."]),
                ctaLabel: "View your certificate", ctaLink: $"{EduBase()}/verify/{Uri.EscapeDataString(cert.Code)}",
                footerHtml: Footer("You're getting this because a tutor gave you a certificate on AutVent Edu.", token, EmailKinds.Results),
                kind: "edu-certificate", options: emailOptions), student.Id);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Certificate email for {Code} could not be queued.", cert.Code);
        }
    }

    // ---------------------------------------------------------------- tutor decisions

    /// <summary>Tells a tutor AutVent set up a course for them, with its join code. Not optional: it's their course.</summary>
    internal async Task<bool> QueueCourseSetUpAsync(EduCourse course, CancellationToken ct)
    {
        try
        {
            var user = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == course.TutorUserId && !x.IsDeleted, ct);
            if (user is null || string.IsNullOrWhiteSpace(user.EmailAddress)) return false;
            var subject = await unitOfWork.Query<EduSubject>().Where(x => x.Id == course.SubjectId).Select(x => x.Name).FirstOrDefaultAsync(ct);
            var lines = new List<string>
            {
                $"Join code: {course.JoinCode}",
                $"Subject: {subject}",
                course.PriceNaira > 0 ? $"Price: NGN {course.PriceNaira.ToString("N0", CultureInfo.InvariantCulture)} for each student" : "Price: free to join",
                course.IsListed ? "Any student can find it and join." : "Only students with the join code can join.",
            };
            if (course.CertificatesEnabled) lines.Add($"Certificates: for students who average {course.PassMark}% or more");
            Queue(EmailTemplates.EduNotice(user.EmailAddress, user.FullName,
                subject: $"AutVent set up your course: {course.Title}",
                eyebrow: "Your course", heading: "Your course is ready",
                intro: "AutVent has set up a course for you on AutVent Edu. It's yours to run: share the join code with your students, and change anything you like.",
                bodyHtml: ChildBlock(course.Title, lines),
                ctaLabel: "Open your course", ctaLink: $"{EduBase()}/tutor/courses/{course.Id}",
                footerHtml: Enc("You're getting this because you teach on AutVent Edu.") + $"<br /><a href=\"{Enc(EduBase() + "/account")}\" style=\"color:#17142B;font-weight:700\">Your account</a>",
                kind: "edu-course-set-up", options: emailOptions), user.Id);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Email about course {CourseId} could not be queued.", course.Id);
            return false;
        }
    }

    /// <summary>Tells a tutor AutVent approved (or didn't approve) their application. Not optional: it's about their account.</summary>
    internal async Task QueueTutorDecisionAsync(EduTutor t, CancellationToken ct)
    {
        try
        {
            if (t.Status is not (EduTutorStatus.Approved or EduTutorStatus.Rejected)) return;
            var user = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == t.UserId && !x.IsDeleted, ct);
            if (user is null || string.IsNullOrWhiteSpace(user.EmailAddress)) return;
            var why = "You're getting this because you applied to teach on AutVent Edu.";
            var footer = Enc(why) + $"<br /><a href=\"{Enc(EduBase() + "/account")}\" style=\"color:#17142B;font-weight:700\">Your account</a>";
            var message = t.Status == EduTutorStatus.Approved
                ? EmailTemplates.EduNotice(user.EmailAddress, user.FullName,
                    subject: "You're approved to teach on AutVent Edu",
                    eyebrow: "Tutor application", heading: "You're approved to teach",
                    intro: "AutVent has approved your tutor account. You can now add questions for open practice and run courses for your own students.",
                    bodyHtml: ChildBlock("Where to start", [
                        "Create a course and share its 6-character join code with your students.",
                        "Add practice sets: random questions from the bank, or ones you pick.",
                        "Turn on certificates for students who reach your pass mark.",
                    ]),
                    ctaLabel: "Go to your tutor page", ctaLink: $"{EduBase()}/tutor",
                    footerHtml: footer, kind: "edu-tutor-approved", options: emailOptions)
                : EmailTemplates.EduNotice(user.EmailAddress, user.FullName,
                    subject: "About your AutVent Edu tutor application",
                    eyebrow: "Tutor application", heading: "Your application needs a few changes",
                    intro: "Thank you for offering to teach on AutVent Edu. We couldn't approve your application this time, but you can update it and send it again.",
                    bodyHtml: string.IsNullOrWhiteSpace(t.ReviewNote) ? "" : ReviewLetter(t.ReviewNote),
                    ctaLabel: "Update your application", ctaLink: $"{EduBase()}/tutor",
                    footerHtml: footer, kind: "edu-tutor-rejected", options: emailOptions);
            Queue(message, user.Id);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Tutor decision email for tutor {TutorId} could not be queued.", t.Id);
        }
    }
}
