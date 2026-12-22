using System.Globalization;
using System.Text.RegularExpressions;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// Broadcasts: emails AutVent's admin sends to people on Edu, such as invitations to a seminar or a class.
/// They go to the audience chosen, never to anyone suspended or who turned off news and invitations,
/// and each has a link that turns those off without signing in.
/// </summary>
public sealed partial class EduService
{
    public const string BroadcastKind = "edu-broadcast";

    /// <summary>Who a broadcast goes to: everyone, students, parents or tutors (approved ones).</summary>
    public static readonly string[] BroadcastAudiences = ["everyone", "students", "parents", "tutors"];

    /// <summary>One person a broadcast goes to. Profile is null for a tutor who has no student or parent profile.</summary>
    internal sealed record BroadcastRecipient(long UserId, string Email, string Name, EduProfile? Profile);

    /// <summary>
    /// Everyone in the audience, one entry per email address. Plan (paid/free) narrows students only.
    /// </summary>
    internal async Task<List<BroadcastRecipient>> BroadcastRecipientsAsync(string audience, string? country, string? plan, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var people = new List<BroadcastRecipient>();

        if (audience is "everyone" or "students" or "parents")
        {
            var profiles = unitOfWork.Query<EduProfile>().Where(x => !x.IsDeleted && !x.IsSuspended && x.EmailNews);
            if (country is not null) profiles = profiles.Where(x => x.Country == country);
            profiles = audience switch
            {
                "students" => profiles.Where(x => x.IsStudent),
                "parents" => profiles.Where(x => x.IsParent),
                _ => profiles,
            };
            if (audience == "students")
            {
                profiles = plan switch
                {
                    "paid" => profiles.Where(x => x.PlanCode != null && x.PlanExpiresAtUtc > now),
                    "free" => profiles.Where(x => x.PlanCode == null || x.PlanExpiresAtUtc == null || x.PlanExpiresAtUtc <= now),
                    _ => profiles,
                };
            }
            var rows = await profiles
                .Join(unitOfWork.Query<User>().Where(u => !u.IsDeleted), p => p.UserId, u => u.Id, (p, u) => new { p, u.EmailAddress, u.FullName })
                .ToListAsync(ct);
            people.AddRange(rows.Select(x => new BroadcastRecipient(x.p.UserId, x.EmailAddress, x.FullName, x.p)));
        }

        if (audience is "everyone" or "tutors")
        {
            var tutors = unitOfWork.Query<EduTutor>().Where(x => !x.IsDeleted && x.Status == EduTutorStatus.Approved);
            if (country is not null) tutors = tutors.Where(x => x.Country == country);
            var rows = await tutors
                .Join(unitOfWork.Query<User>().Where(u => !u.IsDeleted), t => t.UserId, u => u.Id, (t, u) => new { t.UserId, u.EmailAddress, u.FullName })
                .ToListAsync(ct);
            // A tutor who is also a student or parent follows that profile's choice (and suspension).
            var ids = rows.Select(x => x.UserId).ToList();
            var profiles = await unitOfWork.Query<EduProfile>().Where(x => ids.Contains(x.UserId) && !x.IsDeleted).ToDictionaryAsync(x => x.UserId, ct);
            foreach (var t in rows)
            {
                var profile = profiles.GetValueOrDefault(t.UserId);
                if (profile is { EmailNews: false } or { IsSuspended: true }) continue;
                people.Add(new BroadcastRecipient(t.UserId, t.EmailAddress, t.FullName, profile));
            }
        }

        return people
            .Where(x => !string.IsNullOrWhiteSpace(x.Email))
            .GroupBy(x => x.Email.Trim().ToLowerInvariant())
            .Select(g => g.OrderByDescending(x => x.Profile is not null).First())
            .ToList();
    }

    /// <summary>Stores a picture for a broadcast and returns its address. No WebP: some Outlook versions can't show it.</summary>
    internal Task<ApiResponse<object>> UploadBroadcastImageAsync(UploadEduImageRequest r, CancellationToken ct) =>
        SaveImageAsync(r, "broadcast", "edu/broadcasts", "Image added", false, ct);

    /// <summary>Only pictures uploaded here: an outside address could change later, or track the people who open the email.</summary>
    internal bool IsBroadcastImage(string url) => url.Length <= 500 && images.IsOwnImage(url);

    /// <summary>The email for one person. A null token leaves out the "stop these emails" link (a tutor with no profile).</summary>
    internal Common.Email.EmailMessage BroadcastEmail(EduBroadcast b, string email, string name, string? token)
    {
        var body = string.Join("", b.Message.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim()).Where(p => p.Length > 0)
            .Select(p => $"<p style=\"margin:0 0 14px;font-size:15px;line-height:1.6;color:#5B5873;\">{Linked(p).Replace("\n", "<br />")}</p>"));
        if (b.EventAtUtc is not null || !string.IsNullOrWhiteSpace(b.Location))
        {
            var rows = "";
            if (b.EventAtUtc is { } at) rows += DetailRow("When", WhenText(at));
            if (!string.IsNullOrWhiteSpace(b.Location)) rows += DetailRow("Where", b.Location.Trim());
            body += $"<table role=\"presentation\" style=\"width:100%;border-collapse:collapse;margin:4px 0 6px;background:#F4F3FA;border-radius:12px;\">{rows}</table>";
        }
        var hasButton = !string.IsNullOrWhiteSpace(b.ButtonLink) && !string.IsNullOrWhiteSpace(b.ButtonLabel);
        var link = hasButton ? b.ButtonLink!.Trim() : EduBase();
        var heading = string.IsNullOrWhiteSpace(b.Heading) ? b.Subject : b.Heading;
        if (!string.IsNullOrWhiteSpace(b.ImageUrl))
        {
            // It opens the button's link. The width is the card's text width, which Outlook reads from the attribute.
            var alt = string.IsNullOrWhiteSpace(b.ImageAlt) ? heading : b.ImageAlt;
            body = $"<a href=\"{Enc(link)}\" style=\"display:block;margin:0 0 22px;text-decoration:none;color:#17142B;\">"
                + $"<img src=\"{Enc(b.ImageUrl)}\" alt=\"{Enc(alt)}\" width=\"508\" style=\"display:block;width:100%;max-width:508px;height:auto;border:0;border-radius:16px;font-size:14px;line-height:1.5;\" /></a>" + body;
        }
        return EmailTemplates.EduNotice(
            email, name,
            subject: b.Subject,
            eyebrow: string.IsNullOrWhiteSpace(b.Eyebrow) ? "From AutVent Edu" : b.Eyebrow,
            heading: heading,
            intro: "",
            bodyHtml: body,
            ctaLabel: hasButton ? b.ButtonLabel!.Trim() : "Open AutVent Edu",
            ctaLink: link,
            footerHtml: Footer("You're getting this because you're on AutVent Edu.", token, EmailKinds.News),
            kind: BroadcastKind, options: emailOptions);
    }

    // [Instagram](https://…) shows as a tappable word; a bare web or email address becomes a link to itself.
    private static readonly Regex LinkPattern = new(
        @"\[(?<text>[^\]\n]{1,80})\]\((?<url>https?://[^\s)]+)\)|(?<bare>https?://[^\s<>""]*[^\s<>"".,;:!?)\]'])|(?<mail>[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private const string LinkStyle = "color:#0B6B4A;font-weight:700;text-decoration:underline;";

    /// <summary>One paragraph of a broadcast as HTML, with its links made tappable and everything else encoded.</summary>
    internal static string Linked(string text)
    {
        var html = new System.Text.StringBuilder();
        var at = 0;
        foreach (Match m in LinkPattern.Matches(text))
        {
            html.Append(Enc(text[at..m.Index]));
            string href, label;
            if (m.Groups["text"].Success) { href = m.Groups["url"].Value; label = m.Groups["text"].Value; }
            else if (m.Groups["bare"].Success) { href = m.Groups["bare"].Value; label = Regex.Replace(href, "^https?://(www\\.)?", ""); }
            else { href = "mailto:" + m.Groups["mail"].Value; label = m.Groups["mail"].Value; }
            html.Append($"<a href=\"{Enc(href)}\" style=\"{LinkStyle}\">{Enc(label)}</a>");
            at = m.Index + m.Length;
        }
        return html.Append(Enc(text[at..])).ToString();
    }

    private static string DetailRow(string label, string value) =>
        $"<tr><td style=\"padding:10px 14px;width:70px;font-size:13px;font-weight:700;color:#17142B;vertical-align:top;\">{Enc(label)}</td>"
        + $"<td style=\"padding:10px 14px;font-size:14px;line-height:1.5;color:#17142B;\">{Enc(value)}</td></tr>";

    /// <summary>E.g. "Saturday, 20 December 2026 at 10:00 am (WAT)".</summary>
    internal static string WhenText(DateTime utc)
    {
        var wat = DateTime.SpecifyKind(utc, DateTimeKind.Utc) + Wat;
        return wat.ToString("dddd, d MMMM yyyy 'at' h:mm tt", CultureInfo.GetCultureInfo("en-GB")).Replace("AM", "am").Replace("PM", "pm") + " (WAT)";
    }

    /// <summary>
    /// Queues a broadcast to its whole audience, worked out now (so people who joined since it was scheduled get it too).
    /// It's marked Sending first, so a second run never sends it twice.
    /// </summary>
    internal async Task SendBroadcastAsync(EduBroadcast b, CancellationToken ct)
    {
        b.Status = EduBroadcastStatus.Sending;
        b.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(b);
        await unitOfWork.SaveChangesAsync(ct);

        var people = await BroadcastRecipientsAsync(b.Audience, b.Country, b.Plan, ct);
        await QueueBroadcastAsync(b, people, ct);

        b.Status = EduBroadcastStatus.Sent;
        b.SentAtUtc = DateTime.UtcNow;
        b.Recipients = people.Count;
        b.DateUpdated = b.SentAtUtc;
        unitOfWork.Update(b);
        await unitOfWork.SaveChangesAsync(ct);
        logger.LogInformation("Edu broadcast {Id} queued to {Count} people.", b.Id, people.Count);
    }

    private async Task QueueBroadcastAsync(EduBroadcast b, List<BroadcastRecipient> people, CancellationToken ct)
    {
        // Everyone with a profile needs their "stop these emails" token: make the missing ones in one save.
        var missing = people.Where(x => x.Profile is { EmailToken: null or "" }).Select(x => x.Profile!).ToList();
        if (missing.Count > 0)
        {
            var taken = new HashSet<string>();
            foreach (var p in missing)
            {
                string token;
                do token = RandomCode(28);
                while (!taken.Add(token) || await unitOfWork.Query<EduProfile>().AnyAsync(x => x.EmailToken == token, ct));
                p.EmailToken = token;
                unitOfWork.Update(p);
            }
            await unitOfWork.SaveChangesAsync(ct);
        }

        foreach (var person in people)
        {
            Queue(BroadcastEmail(b, person.Email, person.Name, person.Profile?.EmailToken), person.UserId);
        }
    }

    /// <summary>Addresses a broadcast failed to reach, and why the last one failed.</summary>
    internal sealed record BroadcastMissed(HashSet<string> Emails, string? Error);

    internal bool BroadcastsGoingOut => emailQueue.InProgress(BroadcastKind) > 0;

    /// <summary>
    /// Who each sent broadcast failed to reach, from the delivery log: an address that failed and has had no
    /// broadcast with that subject since. The log has no broadcast id, so the subject and the time say which one it was.
    /// </summary>
    internal async Task<Dictionary<long, BroadcastMissed>> MissedBroadcastsAsync(IReadOnlyCollection<EduBroadcast> broadcasts, CancellationToken ct)
    {
        var sent = broadcasts.Where(x => x.Status == EduBroadcastStatus.Sent).ToList();
        if (sent.Count == 0) return [];
        var subjects = sent.Select(x => x.Subject).Distinct().ToList();
        var from = sent.Min(x => x.SendAtUtc);
        var log = await unitOfWork.Query<EmailDelivery>().AsNoTracking()
            .Where(x => x.Kind == BroadcastKind && x.AttemptedAtUtc >= from && subjects.Contains(x.Subject) && x.Status != EmailDeliveryStatus.Skipped)
            .Select(x => new { x.Id, x.Subject, x.ToEmail, x.Status, x.Error, x.AttemptedAtUtc }).ToListAsync(ct);
        return sent.ToDictionary(b => b.Id, b =>
        {
            var mine = log.Where(x => x.Subject == b.Subject && x.AttemptedAtUtc >= b.SendAtUtc).ToList();
            var got = mine.Where(x => x.Status == EmailDeliveryStatus.Sent).Select(x => Address(x.ToEmail)).ToHashSet();
            var failed = mine.Where(x => x.Status == EmailDeliveryStatus.Failed && !got.Contains(Address(x.ToEmail))).ToList();
            return new BroadcastMissed(failed.Select(x => Address(x.ToEmail)).ToHashSet(), failed.MaxBy(x => x.Id)?.Error);
        });
    }

    private static readonly SemaphoreSlim ResendLock = new(1, 1);

    /// <summary>
    /// Sends a broadcast again, only to people it failed to reach who may still get it (not suspended, news still on).
    /// Waits for every broadcast email to finish first, since one still going out isn't in the log yet.
    /// </summary>
    internal async Task<ApiResponse<object>> ResendMissedAsync(EduBroadcast b, CancellationToken ct)
    {
        if (b.Status != EduBroadcastStatus.Sent) return Bad("It hasn't gone out yet");
        if (b.EventAtUtc < DateTime.UtcNow) return Bad("That event has passed, so it can't be sent again");
        await ResendLock.WaitAsync(ct);
        try
        {
            if (BroadcastsGoingOut) return Fail(StatusCodes.Status409Conflict, "Broadcast emails are still going out. Try again in a few minutes.", "StillSending");
            var missed = (await MissedBroadcastsAsync([b], ct))[b.Id].Emails;
            if (missed.Count == 0) return Bad("Everyone it was sent to has got it");
            var people = (await BroadcastRecipientsAsync(b.Audience, b.Country, b.Plan, ct)).Where(x => missed.Contains(Address(x.Email))).ToList();
            if (people.Count == 0) return Bad("The people who missed it have turned off these emails or left");
            await QueueBroadcastAsync(b, people, ct);
            logger.LogInformation("Edu broadcast {Id} queued again to {Count} people who missed it.", b.Id, people.Count);
            return Ok(new { b.Id, recipients = people.Count }, people.Count == 1 ? "Sending to the 1 person who missed it" : $"Sending to the {people.Count:N0} people who missed it");
        }
        finally
        {
            ResendLock.Release();
        }
    }

    private static string Address(string email) => email.Trim().ToLowerInvariant();

    /// <summary>A test of a broadcast, to the admin who wrote it.</summary>
    internal void QueueTest(Common.Email.EmailMessage message, long adminId) => Queue(message, adminId);

    /// <summary>Scheduled broadcasts whose time has come. Run by EduEmailScheduler.</summary>
    public async Task<int> SendDueBroadcastsAsync(DateTime nowUtc, CancellationToken ct)
    {
        var due = await unitOfWork.Query<EduBroadcast>()
            .Where(x => !x.IsDeleted && x.Status == EduBroadcastStatus.Scheduled && x.SendAtUtc <= nowUtc)
            .OrderBy(x => x.SendAtUtc)
            .ToListAsync(ct);
        foreach (var b in due) await SendBroadcastAsync(b, ct);
        return due.Count;
    }
}
