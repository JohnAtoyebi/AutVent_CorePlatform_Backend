using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using static AutVent.CorePlatform.Api.Services.Edu.EduService;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>Organisations on Edu: AutVent checks each one before students can join it, and can suspend one or switch them all off.</summary>
public sealed partial class AdminEduService
{
    public async Task<ApiResponse<object>> OrganisationsAsync(string? status, string? search, int page, int pageSize, CancellationToken ct)
    {
        (page, pageSize) = Paging(page, pageSize);
        var all = unitOfWork.Query<EduOrganisation>().AsNoTracking().Where(x => !x.IsDeleted);
        var counts = await all.GroupBy(x => x.Status).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        if (!string.IsNullOrWhiteSpace(status)) all = all.Where(x => x.Status == status);
        var text = search?.Trim().ToLower();
        var q = all.Join(unitOfWork.Query<User>(), o => o.OwnerUserId, u => u.Id, (o, u) => new { o, u.FullName, u.EmailAddress });
        if (!string.IsNullOrEmpty(text))
            q = q.Where(x => x.o.Name.ToLower().Contains(text) || x.o.ContactPhone.Contains(text) || x.o.State.ToLower().Contains(text) || x.EmailAddress.ToLower().Contains(text) || x.FullName.ToLower().Contains(text));
        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(x => x.o.Status == EduOrganisationStatus.Applied ? 0 : 1).ThenByDescending(x => x.o.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = rows.Select(x => x.o.Id).ToList();
        var students = await unitOfWork.Query<EduOrganisationMember>().Where(x => ids.Contains(x.OrganisationId) && !x.IsDeleted)
            .GroupBy(x => x.OrganisationId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var staff = await unitOfWork.Query<EduOrganisationStaff>().Where(x => ids.Contains(x.OrganisationId) && !x.IsDeleted && x.ApprovedAtUtc != null)
            .GroupBy(x => x.OrganisationId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        return Ok(new
        {
            enabled = (await edu.GetConfigAsync(ct)).Features.Organisations,
            counts = new
            {
                applied = counts.GetValueOrDefault(EduOrganisationStatus.Applied), approved = counts.GetValueOrDefault(EduOrganisationStatus.Approved),
                rejected = counts.GetValueOrDefault(EduOrganisationStatus.Rejected), suspended = counts.GetValueOrDefault(EduOrganisationStatus.Suspended),
            },
            total, page, pageSize,
            organisations = rows.Select(x => new
            {
                x.o.Id, x.o.Name, x.o.Type, x.o.Country, x.o.State, x.o.ContactName, x.o.ContactPhone, x.o.ExpectedStudents, x.o.Website, x.o.Status, x.o.ReviewNote,
                x.o.ApprovedAtUtc, x.o.JoiningOpen, applied = x.o.DateCreated, ownerUserId = x.o.OwnerUserId, ownerName = x.FullName, ownerEmail = x.EmailAddress,
                students = students.GetValueOrDefault(x.o.Id), staff = staff.GetValueOrDefault(x.o.Id),
            }).ToList(),
        });
    }

    public async Task<ApiResponse<object>> DecideOrganisationAsync(long adminId, long id, EduDecisionRequest r, CancellationToken ct)
    {
        var o = await unitOfWork.Query<EduOrganisation>().FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted, ct);
        if (o is null) return NotFound("Organisation");
        var before = o.Status;
        // Each decision only makes sense from some states: e.g. rejecting an approved one would leave its students behind.
        var next = ((r.Decision ?? "").Trim().ToLowerInvariant(), before) switch
        {
            ("approve", EduOrganisationStatus.Applied or EduOrganisationStatus.Rejected) => EduOrganisationStatus.Approved,
            ("reject", EduOrganisationStatus.Applied) => EduOrganisationStatus.Rejected,
            ("suspend", EduOrganisationStatus.Approved) => EduOrganisationStatus.Suspended,
            ("reinstate", EduOrganisationStatus.Suspended) => EduOrganisationStatus.Approved,
            _ => null,
        };
        if (next is null) return Fail(StatusCodes.Status409Conflict, $"{o.Name} is {before.ToLowerInvariant()}, so that can't be done. Reload the list.", "WrongState");
        var note = Clip(r.Note, 1000);
        if (next == EduOrganisationStatus.Rejected && note is null) return Bad("Say what they need to change. We email it to them.");
        o.Status = next;
        o.ReviewNote = note;
        if (next == EduOrganisationStatus.Approved)
        {
            o.ApprovedAtUtc ??= DateTime.UtcNow;
            o.JoinCode ??= await edu.OrganisationCodeAsync(ct);
            o.TutorCode ??= await edu.OrganisationCodeAsync(ct);
        }
        o.DateUpdated = DateTime.UtcNow;
        o.UpdatedBy = adminId.ToString();
        unitOfWork.Update(o);
        await unitOfWork.SaveChangesAsync(ct);
        await auditLog.LogAsync(adminId, AuditAction.EduOrganisationChanged, "EduOrganisation", $"{o.Name}: {before} to {next} on Edu",
            entityId: o.Id, oldValues: before, newValues: next, cancellationToken: ct);
        if (before != EduOrganisationStatus.Suspended) await edu.QueueOrganisationDecisionAsync(o, ct);
        return Ok(new { o.Status }, $"{o.Name} is now {next.ToLowerInvariant()}");
    }

    /// <summary>What an organisation has told its students, removed ones too, so AutVent can look into a complaint.</summary>
    public async Task<ApiResponse<object>> OrganisationNoticesAsync(long id, CancellationToken ct)
    {
        var rows = await unitOfWork.Query<EduOrganisationNotice>().AsNoTracking().Where(x => x.OrganisationId == id).OrderByDescending(x => x.Id).Take(50).ToListAsync(ct);
        return Ok(new { notices = rows.Select(x => new { x.Id, x.Title, x.Body, x.AuthorName, x.EmailedTo, sentAt = DateTime.SpecifyKind(x.DateCreated, DateTimeKind.Utc), removed = x.IsDeleted }).ToList() });
    }

    public async Task<ApiResponse<object>> SwitchOrganisationsAsync(long adminId, bool on, CancellationToken ct)
    {
        var config = await edu.GetConfigAsync(ct);
        if (config.Features.Organisations != on)
        {
            config.Features.Organisations = on;
            await edu.SaveConfigAsync(config, (await AdminAsync(adminId, ct)).FullName, ct);
            await auditLog.LogAsync(adminId, AuditAction.EduOrganisationChanged, "EduConfig",
                on ? "Switched on organisations on Edu" : "Switched off organisations on Edu", cancellationToken: ct);
        }
        return Ok(new { enabled = on }, on ? "Organisations can register" : "Organisations are switched off");
    }
}
