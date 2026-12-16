using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>Broadcasts: emails to people on Edu, e.g. invitations to seminars and classes. See EduService.Broadcasts.</summary>
public sealed partial class AdminEduService
{
    public async Task<ApiResponse<object>> BroadcastsAsync(int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize <= 0 ? 25 : pageSize);
        var q = unitOfWork.Query<EduBroadcast>().Where(x => !x.IsDeleted);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(x => x.SendAtUtc).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var missed = await edu.MissedBroadcastsAsync(rows, ct);
        return Ok(new
        {
            total, page, pageSize, goingOut = edu.BroadcastsGoingOut,
            broadcasts = rows.Select(x => new
            {
                x.Id, x.Subject, x.Eyebrow, x.Heading, x.Message, x.EventAtUtc, x.Location, x.ButtonLabel, x.ButtonLink, x.ImageUrl, x.ImageAlt,
                x.Audience, x.Country, x.Plan, x.Status, x.SendAtUtc, x.SentAtUtc, x.Recipients, createdBy = x.CreatedByName, created = x.DateCreated,
                missed = missed.GetValueOrDefault(x.Id)?.Emails.Count ?? 0, missedError = missed.GetValueOrDefault(x.Id)?.Error,
            }).ToList(),
        });
    }

    /// <summary>How many people a broadcast to this audience would reach right now.</summary>
    public async Task<ApiResponse<object>> BroadcastAudienceAsync(string? audience, string? country, string? plan, CancellationToken ct)
    {
        var (a, c, p, error) = Audience(audience, country, plan);
        if (error is not null) return error;
        var people = await edu.BroadcastRecipientsAsync(a, c, p, ct);
        return Ok(new { recipients = people.Count });
    }

    /// <summary>Sends the broadcast now, or schedules it for SendAtUtc.</summary>
    public async Task<ApiResponse<object>> CreateBroadcastAsync(long adminId, EduBroadcastRequest r, CancellationToken ct)
    {
        var (b, error) = Build(r);
        if (error is not null) return error;
        var admin = await AdminAsync(adminId, ct);
        var now = DateTime.UtcNow;
        var later = r.SendAtUtc is { } at && at > now.AddMinutes(1);
        if (later && r.SendAtUtc > now.AddDays(180)) return Bad("Schedule it within the next 6 months");
        b!.SendAtUtc = later ? DateTime.SpecifyKind(r.SendAtUtc!.Value, DateTimeKind.Utc) : now;
        b.CreatedByName = admin.FullName;
        b.CreatedBy = admin.EmailAddress;
        b.DateCreated = now;
        b.IsActive = true;
        await unitOfWork.CreateAsync(b, ct);
        await unitOfWork.SaveChangesAsync(ct);

        if (later) return Ok(new { b.Id, b.Status, b.SendAtUtc }, $"Scheduled for {WhenText(b.SendAtUtc)}");
        await edu.SendBroadcastAsync(b, ct);
        return Ok(new { b.Id, b.Status, b.Recipients }, b.Recipients == 1 ? "Sent to 1 person" : $"Sent to {b.Recipients:N0} people");
    }

    /// <summary>The broadcast as it would look, emailed to the admin only. Nothing is saved.</summary>
    public async Task<ApiResponse<object>> TestBroadcastAsync(long adminId, EduBroadcastRequest r, CancellationToken ct)
    {
        var (b, error) = Build(r);
        if (error is not null) return error;
        var admin = await AdminAsync(adminId, ct);
        if (string.IsNullOrWhiteSpace(admin.EmailAddress)) return Bad("Your admin account has no email address");
        var message = edu.BroadcastEmail(b!, admin.EmailAddress, admin.FullName, null);
        edu.QueueTest(message, adminId);
        return Ok(new { to = admin.EmailAddress }, $"Test sent to {admin.EmailAddress}");
    }

    public async Task<ApiResponse<object>> CancelBroadcastAsync(long adminId, long id, CancellationToken ct)
    {
        var b = await unitOfWork.Query<EduBroadcast>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (b is null) return NotFound("Broadcast");
        if (b.Status != EduBroadcastStatus.Scheduled) return Bad(b.Status == EduBroadcastStatus.Cancelled ? "It's already cancelled" : "It has already gone out");
        var admin = await AdminAsync(adminId, ct);
        b.Status = EduBroadcastStatus.Cancelled;
        b.DateUpdated = DateTime.UtcNow;
        b.UpdatedBy = admin.EmailAddress;
        unitOfWork.Update(b);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { b.Id, b.Status }, "Broadcast cancelled");
    }

    /// <summary>Sends it again to the people whose email failed, and nobody else.</summary>
    public async Task<ApiResponse<object>> ResendMissedBroadcastAsync(long id, CancellationToken ct)
    {
        var b = await unitOfWork.Query<EduBroadcast>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        return b is null ? NotFound("Broadcast") : await edu.ResendMissedAsync(b, ct);
    }

    private static (string Audience, string? Country, string? Plan, ApiResponse<object>? Error) Audience(string? audience, string? country, string? plan)
    {
        var a = (audience ?? "everyone").Trim().ToLowerInvariant();
        if (!BroadcastAudiences.Contains(a)) return (a, null, null, Bad("Choose who it goes to"));
        var c = string.IsNullOrWhiteSpace(country) ? null : CountryCode(country);
        if (!string.IsNullOrWhiteSpace(country) && c is null) return (a, null, null, Bad("Choose a country"));
        var p = (plan ?? "").Trim().ToLowerInvariant() switch { "paid" => "paid", "free" => "free", _ => null };
        return (a, c, a == "students" ? p : null, null);
    }

    private (EduBroadcast? Broadcast, ApiResponse<object>? Error) Build(EduBroadcastRequest r)
    {
        var (audience, country, plan, error) = Audience(r.Audience, r.Country, r.Plan);
        if (error is not null) return (null, error);
        var subject = (r.Subject ?? "").Trim();
        var message = (r.Message ?? "").Trim();
        var label = (r.ButtonLabel ?? "").Trim();
        var link = (r.ButtonLink ?? "").Trim();
        if (subject.Length == 0) return (null, Bad("Add a subject"));
        if (subject.Length > 150) return (null, Bad("Keep the subject under 150 characters"));
        if (message.Length == 0) return (null, Bad("Write the message"));
        if (message.Length > 5000) return (null, Bad("Keep the message under 5,000 characters"));
        if ((r.Eyebrow ?? "").Trim().Length > 60) return (null, Bad("Keep the label above the heading under 60 characters"));
        if ((r.Heading ?? "").Trim().Length > 150) return (null, Bad("Keep the heading under 150 characters"));
        if ((r.Location ?? "").Trim().Length > 200) return (null, Bad("Keep the place under 200 characters"));
        if (link.Length > 0 || label.Length > 0)
        {
            if (label.Length == 0) return (null, Bad("Add the button's text, e.g. Register"));
            if (label.Length > 40) return (null, Bad("Keep the button's text under 40 characters"));
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || link.Length > 500)
                return (null, Bad("The button's link must be a full https:// address"));
        }
        var image = string.IsNullOrWhiteSpace(r.ImageUrl) ? null : r.ImageUrl.Trim();
        var alt = (r.ImageAlt ?? "").Trim();
        if (image is not null && !edu.IsBroadcastImage(image)) return (null, Bad("Upload the image here instead of linking to it"));
        if (alt.Length > 300) return (null, Bad("Keep the image's description under 300 characters"));
        return (new EduBroadcast
        {
            Subject = subject,
            Eyebrow = (r.Eyebrow ?? "").Trim(),
            Heading = (r.Heading ?? "").Trim(),
            Message = message,
            EventAtUtc = r.EventAtUtc is { } e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : null,
            Location = string.IsNullOrWhiteSpace(r.Location) ? null : r.Location.Trim(),
            ButtonLabel = label.Length == 0 ? null : label,
            ButtonLink = link.Length == 0 ? null : link,
            ImageUrl = image,
            ImageAlt = image is null || alt.Length == 0 ? null : alt,
            Audience = audience,
            Country = country,
            Plan = plan,
            Status = EduBroadcastStatus.Scheduled,
        }, null);
    }
}
