using System.Net.Mail;
using System.Text.RegularExpressions;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Api.Infrastructure.Email;
using AutVent.CorePlatform.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AutVent.CorePlatform.Api.Services.Edu;

/// <summary>
/// Schools, tutorial centres and other groups on Edu. One registers, AutVent approves it, and students join with its code after
/// reading what it will see: their name, and their scores in practice, mocks and its own courses from the day they join. Never their email, phone,
/// answers, messages, payments or courses with other tutors. Many students are under 18, so nothing here widens that without them agreeing.
/// </summary>
public sealed partial class EduService
{
    private const int OrganisationPageSize = 25;
    private const int OrganisationMaxStaff = 200;
    private const int OrganisationsPerStudent = 5;
    /// <summary>A subject needs this many answers from the group before it's ranked.</summary>
    private const int OrganisationLeastAnswers = 10;
    private static readonly TimeSpan InviteLife = TimeSpan.FromDays(14);
    private const int InvitesAtOnce = 100;
    private const int InvitesPerDay = 300;

    private IQueryable<EduOrganisation> Organisations => unitOfWork.Query<EduOrganisation>().Where(x => !x.IsDeleted);
    private IQueryable<EduOrganisationMember> OrganisationMembers => unitOfWork.Query<EduOrganisationMember>().Where(x => !x.IsDeleted);
    private IQueryable<EduOrganisationStaff> AllOrganisationStaff => unitOfWork.Query<EduOrganisationStaff>().Where(x => !x.IsDeleted);
    /// <summary>Tutors the organisation has let in. Someone still waiting isn't one of them, so they get no access anywhere.</summary>
    private IQueryable<EduOrganisationStaff> OrganisationStaff => AllOrganisationStaff.Where(x => x.ApprovedAtUtc != null);

    // ---------------------------------------------------------------- registering

    /// <summary>The organisations this person runs or helps with, for the menu.</summary>
    private async Task<List<object>> MyOrganisationsAsync(long userId, CancellationToken ct)
    {
        var rows = await Organisations.AsNoTracking()
            .Where(o => o.OwnerUserId == userId || (o.Status == EduOrganisationStatus.Approved && AllOrganisationStaff.Any(s => s.OrganisationId == o.Id && s.UserId == userId)))
            .OrderByDescending(o => o.OwnerUserId == userId).ThenBy(o => o.Name).ToListAsync(ct);
        var waiting = rows.Count == 0 ? [] : await AllOrganisationStaff.Where(s => s.UserId == userId && s.ApprovedAtUtc == null).Select(s => s.OrganisationId).ToListAsync(ct);
        return rows.Select(o =>
        {
            var owner = o.OwnerUserId == userId;
            return (object)new
            {
                o.Id, o.Name, o.Status, isOwner = owner,
                // Used the tutor code; the owner hasn't let them in yet.
                waiting = !owner && waiting.Contains(o.Id),
                // As with tutors: only a turned-down application is told why.
                reviewNote = owner && o.Status == EduOrganisationStatus.Rejected ? o.ReviewNote : null,
                // What they told us, to fill the form in again while AutVent hasn't approved it.
                details = owner && o.Status is EduOrganisationStatus.Applied or EduOrganisationStatus.Rejected
                    ? new { o.Name, o.Type, o.Country, o.State, o.ContactName, o.ContactPhone, o.ExpectedStudents, o.Website } : null,
            };
        }).ToList();
    }

    /// <summary>
    /// Registers the caller's organisation, or changes one AutVent hasn't approved yet. Once approved, the details are what
    /// AutVent checked and students agreed to share with, so they only change through AutVent.
    /// </summary>
    public async Task<ApiResponse<object>> SaveOrganisationAsync(long userId, SaveEduOrganisationRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.Organisations, "Registering an organisation") is { } off) return off;

        var name = Clip(r.Name, 160);
        if (name is null || name.Length < 3) return Bad("Write your organisation's full name");
        var type = EduOrganisationType.All.FirstOrDefault(t => string.Equals(t, r.Type?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (type is null) return Bad("Choose what kind of organisation it is");
        var country = CountryCode(r.Country);
        if (country is null) return Bad("Choose your country");
        var state = Clip(r.State, 80);
        if (state is null) return Bad("Write the state or region you're in");
        var contact = Clip(r.ContactName, 160);
        if (contact is null) return Bad("Write the name of the person we should speak to");
        var phone = (r.ContactPhone ?? "").Trim();
        if (!Regex.IsMatch(phone, @"^\+?[0-9][0-9 ()\-]{5,22}[0-9]\z")) return Bad("Enter a phone number we can call, like 0803 123 4567");
        if (r.ExpectedStudents is < 1 or > 100_000) return Bad("Tell us roughly how many students you have");
        var website = Clip(r.Website, 300);
        if (website is not null)
        {
            if (!website.Contains("://")) website = "https://" + website;
            if (!Uri.TryCreate(website, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https") || !url.Host.Contains('.') || website.Length > 300)
                return Bad("Check the website link, or leave it blank");
        }

        var now = DateTime.UtcNow;
        var o = await Organisations.FirstOrDefaultAsync(x => x.OwnerUserId == userId, ct);
        if (o?.Status == EduOrganisationStatus.Suspended) return OrganisationSuspended();
        if (o?.Status == EduOrganisationStatus.Approved)
            return Fail(StatusCodes.Status409Conflict, "Your organisation is already approved. Contact AutVent to change its details.", "AlreadyApproved");
        // A changed or repeated application needs a fresh look; the first one is confirmed by email.
        var fresh = o is null || o.Status == EduOrganisationStatus.Rejected;
        var isNew = o is null;
        o ??= new EduOrganisation { OwnerUserId = userId, IsActive = true, CreatedBy = userId.ToString(), DateCreated = now };
        o.Name = name;
        o.Type = type;
        o.Country = country;
        o.State = state;
        o.ContactName = contact;
        o.ContactPhone = phone;
        o.ExpectedStudents = r.ExpectedStudents;
        o.Website = website;
        o.Status = EduOrganisationStatus.Applied;
        o.ReviewNote = null;
        o.DateUpdated = now;
        if (isNew) await unitOfWork.CreateAsync(o, ct); else unitOfWork.Update(o);
        try { await unitOfWork.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (IsDuplicate(ex)) { return Fail(StatusCodes.Status409Conflict, "You've already registered an organisation. Refresh to see it.", "AlreadyRegistered"); } // Send tapped twice
        if (fresh) QueueOrganisationReceived(o, ctx.User);
        return Ok(new { o.Id, o.Status }, "Thanks. AutVent will check your details and email you.");
    }

    private static bool IsDuplicate(DbUpdateException ex) => ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static ApiResponse<object> OrganisationSuspended() =>
        Fail(StatusCodes.Status403Forbidden, "This organisation is suspended on AutVent Edu. Contact support.", "OrganisationSuspended");

    // ---------------------------------------------------------------- joining

    /// <summary>The organisation a code opens, and whether it's the tutors' code.</summary>
    private async Task<(EduOrganisation? Org, bool Tutor)> OpenOrganisationAsync(string? code, CancellationToken ct)
    {
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (c.Length is < 6 or > 12) return (null, false);
        var o = await Organisations.AsNoTracking().FirstOrDefaultAsync(x => (x.JoinCode == c || x.TutorCode == c) && x.Status == EduOrganisationStatus.Approved && x.JoiningOpen, ct);
        return (o, o?.TutorCode == c);
    }

    private static ApiResponse<object> NoSuchOrganisation() =>
        Fail(StatusCodes.Status404NotFound, "That code isn't taking new people. Ask your organisation for a new one.", "NotFound");

    /// <summary>Who a code belongs to, shown before signing in. Nothing about its students or tutors.</summary>
    public async Task<ApiResponse<object>> OrganisationByCodeAsync(string code, CancellationToken ct)
    {
        var cfg = await GetConfigAsync(ct);
        if (!cfg.Enabled || !cfg.Features.Organisations) return NoSuchOrganisation();
        var (o, tutor) = await OpenOrganisationAsync(code, ct);
        return o is null ? NoSuchOrganisation() : Ok(new
        {
            o.Id, o.Name, o.Type, o.State, o.Country, role = tutor ? EduOrganisationRole.Tutor : EduOrganisationRole.Student,
            referralCode = tutor ? null : await OrganisationReferralCodeAsync(o, ct),
        });
    }

    /// <summary>The code new students' sign-ups count towards, when AutVent lets this organisation earn from referrals.</summary>
    private async Task<string?> OrganisationReferralCodeAsync(EduOrganisation o, CancellationToken ct) => !o.ReferralEarnings ? null
        : await unitOfWork.Query<User>().Where(x => x.Id == o.OwnerUserId && !x.IsDeleted).Select(x => x.ReferralCode).FirstOrDefaultAsync(ct);

    /// <summary>
    /// The organisation whose owner has this referral code. Owners share that link too, so its students are shown the
    /// organisation's own join page after signing up; joining is still their choice.
    /// </summary>
    public async Task<ApiResponse<object>> OrganisationByReferralAsync(string code, CancellationToken ct)
    {
        var cfg = await GetConfigAsync(ct);
        var c = (code ?? "").Trim().ToUpperInvariant();
        if (!cfg.Enabled || !cfg.Features.Organisations || c.Length is < 4 or > 20) return NoSuchOrganisation();
        var o = await Organisations.AsNoTracking().FirstOrDefaultAsync(x => x.Status == EduOrganisationStatus.Approved && x.JoiningOpen && x.JoinCode != null
            && unitOfWork.Query<User>().Any(u => u.Id == x.OwnerUserId && u.ReferralCode == c && !u.IsDeleted), ct);
        return o is null ? NoSuchOrganisation() : Ok(new { o.Name, joinCode = o.JoinCode });
    }

    /// <summary>
    /// Students who signed up with the owner's referral code but never joined the organisation, so it can't see them.
    /// Someone who joined and left isn't one of them: they chose to.
    /// </summary>
    internal IQueryable<User> ReferredNotJoined(EduOrganisation o) => unitOfWork.Query<User>().Where(u => !u.IsDeleted
        && unitOfWork.Query<ReferralRecord>().Any(r => r.ReferrerId == o.OwnerUserId && r.ReferredUserId == u.Id && !r.IsDeleted)
        && unitOfWork.Query<EduProfile>().Any(p => p.UserId == u.Id && p.IsStudent && !p.IsDeleted)
        && !unitOfWork.Query<EduOrganisationMember>().Any(m => m.OrganisationId == o.Id && m.UserId == u.Id)
        && !AllOrganisationStaff.Any(s => s.OrganisationId == o.Id && s.UserId == u.Id));

    /// <summary>Joins with a code: a student is in at once, having agreed to what's shared; a tutor waits for the owner.</summary>
    public async Task<ApiResponse<object>> JoinOrganisationAsync(long userId, JoinEduOrganisationRequest r, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        if (Feature(ctx!.Config.Features.Organisations, "Joining an organisation") is { } off) return off;
        var (o, tutor) = await OpenOrganisationAsync(r.Code, ct);
        if (o is null) return NoSuchOrganisation();
        return tutor ? await JoinAsTutorAsync(ctx, o, approved: false, ct) : await JoinAsStudentAsync(ctx, o, r.Agreed, ct);
    }

    private async Task<ApiResponse<object>> JoinAsStudentAsync(EduCtx ctx, EduOrganisation o, bool agreed, CancellationToken ct)
    {
        var userId = ctx.UserId;
        if (ctx.Profile is not { IsStudent: true }) return Fail(StatusCodes.Status409Conflict, "Set up your student account first", "NotStudent");
        if (o.OwnerUserId == userId || await AllOrganisationStaff.AnyAsync(x => x.OrganisationId == o.Id && x.UserId == userId, ct))
            return Bad($"You're on {o.Name}'s team, so you can't also join it as a student");
        if (!agreed) return Bad($"Agree to share your scores with {o.Name} to join");
        var mine = await OrganisationMembers.Where(x => x.UserId == userId).Select(x => x.OrganisationId).ToListAsync(ct);
        var joined = Ok(new { o.Id, o.Name, role = EduOrganisationRole.Student, waiting = false }, $"You've joined {o.Name}");
        if (mine.Contains(o.Id)) return joined;
        if (mine.Count >= OrganisationsPerStudent) return Bad($"You can be in up to {OrganisationsPerStudent} organisations. Leave one in Account first.");
        var now = DateTime.UtcNow;
        // What was said before they joined isn't "new".
        var lastMessage = await Messages.Where(x => x.OrganisationId == o.Id && x.StudentUserId == userId).MaxAsync(x => (long?)x.Id, ct) ?? 0;
        await unitOfWork.CreateAsync(new EduOrganisationMember
        {
            OrganisationId = o.Id, UserId = userId, JoinedAtUtc = now,
            NoticeReadId = await Notices.Where(x => x.OrganisationId == o.Id).MaxAsync(x => (long?)x.Id, ct) ?? 0,
            StudentReadId = lastMessage, OrganisationReadId = lastMessage, IsActive = true, CreatedBy = userId.ToString(), DateCreated = now
        }, ct);
        try { await unitOfWork.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (IsDuplicate(ex)) { } // Join tapped twice
        return joined;
    }

    private async Task<ApiResponse<object>> JoinAsTutorAsync(EduCtx ctx, EduOrganisation o, bool approved, CancellationToken ct)
    {
        var userId = ctx.UserId;
        ApiResponse<object> Result(bool isIn) => Ok(new { o.Id, o.Name, role = EduOrganisationRole.Tutor, waiting = !isIn },
            isIn ? $"You're on {o.Name}'s team" : $"Sent. {o.Name} will let you in once they've checked it's you.");
        if (o.OwnerUserId == userId) return Bad("You run this organisation");
        // Tutors see the students' names and scores, so they can't also be one of them.
        if (await OrganisationMembers.AnyAsync(x => x.OrganisationId == o.Id && x.UserId == userId, ct))
            return Bad($"You joined {o.Name} as a student. Leave it in Account first.");
        var s = await AllOrganisationStaff.FirstOrDefaultAsync(x => x.OrganisationId == o.Id && x.UserId == userId, ct);
        if (s?.ApprovedAtUtc is not null) return Result(true);
        if (s is not null && !approved) return Result(false);
        var now = DateTime.UtcNow;
        if (s is null)
        {
            if (await AllOrganisationStaff.CountAsync(x => x.OrganisationId == o.Id, ct) >= OrganisationMaxStaff) return Bad("This organisation's team is full. Ask them to make room.");
            await unitOfWork.CreateAsync(new EduOrganisationStaff
            {
                OrganisationId = o.Id, UserId = userId, ApprovedAtUtc = approved ? now : null, IsActive = true, CreatedBy = userId.ToString(), DateCreated = now
            }, ct);
        }
        else
        {
            s.ApprovedAtUtc = now;
            s.DateUpdated = now;
            unitOfWork.Update(s);
        }
        try { await unitOfWork.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (IsDuplicate(ex)) { return Result(approved); } // Join tapped twice
        if (!approved) await QueueTutorWaitingAsync(o, ctx.User, ct);
        return Result(approved);
    }

    /// <summary>The organisations following this student. Works while the feature is off, so they can always leave.</summary>
    public async Task<ApiResponse<object>> JoinedOrganisationsAsync(long userId, CancellationToken ct)
    {
        var rows = await OrganisationMembers.Where(x => x.UserId == userId)
            .Join(Organisations, m => m.OrganisationId, o => o.Id, (m, o) => new
            {
                o.Id, o.Name, o.Type, since = m.JoinedAtUtc, open = o.Status == EduOrganisationStatus.Approved,
                newMessages = Messages.Count(x => x.OrganisationId == o.Id && x.StudentUserId == userId && x.FromOrganisation && x.Id > m.StudentReadId),
            })
            .OrderBy(x => x.since).ToListAsync(ct);
        return Ok(new { organisations = rows });
    }

    public Task<ApiResponse<object>> LeaveOrganisationAsync(long userId, long id, CancellationToken ct) => EndMembershipAsync(userId, id, "You've left. They can't see your scores any more.", ct);

    private async Task<ApiResponse<object>> EndMembershipAsync(long studentUserId, long organisationId, string done, CancellationToken ct)
    {
        var m = await OrganisationMembers.FirstOrDefaultAsync(x => x.UserId == studentUserId && x.OrganisationId == organisationId, ct);
        if (m is null) return Ok(new { removed = true }, done);
        var now = DateTime.UtcNow;
        m.IsDeleted = true;
        m.DateDeleted = now;
        unitOfWork.Update(m);
        // Its own courses show their scores too, so leaving the organisation leaves those.
        var courseIds = OrganisationCourses(organisationId).Select(x => x.Id);
        foreach (var e in await unitOfWork.Query<EduEnrollment>().Where(x => x.UserId == studentUserId && !x.IsDeleted && courseIds.Contains(x.CourseId)).ToListAsync(ct))
        {
            e.IsDeleted = true;
            e.DateDeleted = now;
            unitOfWork.Update(e);
        }
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { removed = true }, done);
    }

    // ---------------------------------------------------------------- the organisation's own pages

    /// <summary>
    /// The organisation, if the caller runs it or is on its staff, it's approved, and organisations are switched on. Every read of a
    /// student's work goes through here. Someone else's organisation answers "not found", the same as one that doesn't exist.
    /// </summary>
    private async Task<(EduOrganisation? Org, ApiResponse<object>? Error)> OrganisationForAsync(long userId, long id, bool ownerOnly, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return (null, err);
        if (Feature(ctx!.Config.Features.Organisations, "Organisations") is { } off) return (null, off);
        var o = await Organisations.FirstOrDefaultAsync(x => x.Id == id, ct);
        var owner = o?.OwnerUserId == userId;
        if (o is null || (!owner && !await OrganisationStaff.AnyAsync(x => x.OrganisationId == id && x.UserId == userId, ct))) return (null, NotFound("Organisation"));
        if (o.Status == EduOrganisationStatus.Suspended) return (null, OrganisationSuspended());
        if (o.Status != EduOrganisationStatus.Approved) return (null, Fail(StatusCodes.Status403Forbidden, "AutVent hasn't approved this organisation yet", "NotApproved"));
        if (ownerOnly && !owner) return (null, Fail(StatusCodes.Status403Forbidden, "Only the person who registered the organisation can do this", "NotOwner"));
        return (o, null);
    }

    /// <summary>The dashboard: who's in, who's practising, and the group's weakest subjects over the last <paramref name="days"/> days.</summary>
    public async Task<ApiResponse<object>> OrganisationAsync(long userId, long id, int days, string? search, string? sort, int page, CancellationToken ct)
    {
        var (o, err) = await OrganisationForAsync(userId, id, false, ct);
        if (err is not null) return err;
        days = days is 7 or 30 or 90 ? days : 30;
        var since = DateTime.UtcNow.AddDays(-days);

        var students = await OrganisationMembers.Where(m => m.OrganisationId == id)
            .Join(unitOfWork.Query<User>().Where(u => !u.IsDeleted), m => m.UserId, u => u.Id, (m, u) => new { m.UserId, u.FullName, m.JoinedAtUtc })
            .AsNoTracking().ToListAsync(ct);
        var courses = await OrganisationCourses(id).AsNoTracking().OrderByDescending(x => x.Id).ToListAsync(ct);
        var courseIds = courses.Select(x => x.Id).ToList();
        // Only what each student agreed to: practice, mocks and this organisation's own courses, started after joining.
        var sat = (await OrganisationMembers.Where(m => m.OrganisationId == id)
            .Join(unitOfWork.Query<EduSession>().Where(s => !s.IsDeleted && s.Status == "Submitted" && s.SubmittedAtUtc >= since
                    && (s.Mode != "Course" || (s.CourseId != null && courseIds.Contains(s.CourseId.Value)))),
                m => m.UserId, s => s.UserId, (m, s) => new { m.JoinedAtUtc, s })
            .Where(x => x.s.StartedAtUtc >= x.JoinedAtUtc)
            .Select(x => new { x.s.UserId, x.s.Mode, x.s.ExamId, x.s.Title, x.s.Score, x.s.QuestionCount, x.s.SubmittedAtUtc, x.s.BreakdownJson })
            .AsNoTracking().ToListAsync(ct));
        var byStudent = sat.ToLookup(x => x.UserId);
        var jambIds = await JambIdsAsync(ct);

        var rows = students.Select(m =>
        {
            var tests = byStudent[m.UserId].ToList();
            var mocks = tests.Where(t => t.Mode == "Mock").OrderByDescending(t => t.SubmittedAtUtc).ToList();
            var last = mocks.FirstOrDefault();
            return new
            {
                m.UserId, name = m.FullName, joinedAtUtc = m.JoinedAtUtc,
                tests = tests.Count, answered = tests.Sum(t => t.QuestionCount), percent = Percent(tests.Sum(t => t.Score), tests.Sum(t => t.QuestionCount)),
                mocks = mocks.Count,
                lastMock = last is null ? null : new { last.Title, percent = Percent(last.Score, last.QuestionCount), outOf400 = JambScore(last.Mode, last.ExamId, last.BreakdownJson, jambIds) },
                lastActiveUtc = tests.Max(t => t.SubmittedAtUtc),
            };
        }).ToList();

        var subjects = sat.SelectMany(x => (Read<List<SubjectScore>>(x.BreakdownJson) ?? []).Select(b => new { x.UserId, b }))
            .GroupBy(x => x.b.SubjectId)
            .Select(g => new
            {
                subjectId = g.Key, name = g.First().b.Name, answered = g.Sum(x => x.b.Total),
                percent = Percent(g.Sum(x => x.b.Score), g.Sum(x => x.b.Total)), students = g.Select(x => x.UserId).Distinct().Count(),
            })
            .Where(x => x.answered >= OrganisationLeastAnswers).OrderBy(x => x.percent).ThenByDescending(x => x.answered).ToList();

        var found = string.IsNullOrWhiteSpace(search) ? rows : rows.Where(x => x.name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        var ordered = sort switch
        {
            "recent" => found.OrderByDescending(x => x.lastActiveUtc ?? DateTime.MinValue).ThenBy(x => x.name),
            "highest" => found.OrderBy(x => x.answered == 0).ThenByDescending(x => x.percent).ThenBy(x => x.name),
            "lowest" => found.OrderBy(x => x.answered == 0).ThenBy(x => x.percent).ThenBy(x => x.name),
            "quiet" => found.OrderBy(x => x.lastActiveUtc ?? DateTime.MinValue).ThenBy(x => x.name),
            _ => found.OrderBy(x => x.name, StringComparer.OrdinalIgnoreCase),
        };
        var pages = Math.Max(1, (int)Math.Ceiling(found.Count / (double)OrganisationPageSize));
        page = Math.Clamp(page, 1, pages);

        var isOwner = o!.OwnerUserId == userId;
        var staff = await AllOrganisationStaff.Where(x => x.OrganisationId == id && (isOwner || x.ApprovedAtUtc != null))
            .Join(unitOfWork.Query<User>().Where(u => !u.IsDeleted), x => x.UserId, u => u.Id, (x, u) => new { x.Id, name = u.FullName, email = isOwner ? u.EmailAddress : null, waiting = x.ApprovedAtUtc == null })
            .OrderByDescending(x => x.waiting).ThenBy(x => x.name).ToListAsync(ct);
        var ownerName = await unitOfWork.Query<User>().Where(x => x.Id == o.OwnerUserId).Select(x => x.FullName).FirstOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        var invites = await unitOfWork.Query<EduOrganisationInvite>().AsNoTracking()
            .Where(x => x.OrganisationId == id && !x.IsDeleted && x.AcceptedAtUtc == null && (isOwner || x.Role == EduOrganisationRole.Student))
            .OrderByDescending(x => x.SentAtUtc).ThenBy(x => x.Email).Take(300)
            .Select(x => new { x.Id, x.Email, x.Role, x.SentAtUtc, expired = x.ExpiresAtUtc <= now }).ToListAsync(ct);
        var mockTests = sat.Where(x => x.Mode == "Mock").ToList();
        return Ok(new
        {
            organisation = new { o.Id, o.Name, o.Type, o.State, o.Country, o.JoinCode, tutorCode = isOwner ? o.TutorCode : null, o.JoiningOpen, isOwner, ownerName },
            days,
            summary = new
            {
                students = rows.Count, active = rows.Count(x => x.tests > 0), tests = sat.Count, answered = sat.Sum(x => x.QuestionCount),
                percent = Percent(sat.Sum(x => x.Score), sat.Sum(x => x.QuestionCount)),
                mocks = mockTests.Count, mockPercent = Percent(mockTests.Sum(x => x.Score), mockTests.Sum(x => x.QuestionCount)),
            },
            subjects,
            courses = await CourseRowsAsync(courses, ct),
            notices = await NoticeRowsAsync(id, 20, ct),
            students = ordered.Skip((page - 1) * OrganisationPageSize).Take(OrganisationPageSize).ToList(),
            paging = new { page, pageSize = OrganisationPageSize, total = found.Count, pages },
            staff, invites,
            unreadMessages = await UnreadConversationsAsync(id, ct),
            referredNotJoined = isOwner ? await ReferredNotJoined(o).CountAsync(ct) : 0,
        });
    }

    /// <summary>One student's scores since they joined.</summary>
    public async Task<ApiResponse<object>> OrganisationStudentAsync(long userId, long id, long studentUserId, CancellationToken ct)
    {
        var (o, err) = await OrganisationForAsync(userId, id, false, ct);
        if (err is not null) return err;
        var m = await OrganisationMembers.Where(x => x.OrganisationId == id && x.UserId == studentUserId)
            .Join(unitOfWork.Query<User>().Where(u => !u.IsDeleted), x => x.UserId, u => u.Id, (x, u) => new { x.UserId, u.FullName, x.JoinedAtUtc }).FirstOrDefaultAsync(ct);
        if (m is null) return NotFound("Student");
        var courseIds = await OrganisationCourses(id).Select(x => x.Id).ToListAsync(ct);
        return Ok(new
        {
            organisation = new { o!.Id, o.Name, isOwner = o.OwnerUserId == userId },
            m.UserId, name = m.FullName, joinedAtUtc = m.JoinedAtUtc, progress = await ProgressDataAsync(m.UserId, m.JoinedAtUtc, courseIds, ct),
        });
    }

    public async Task<ApiResponse<object>> RemoveOrganisationStudentAsync(long userId, long id, long studentUserId, CancellationToken ct)
    {
        var (_, err) = await OrganisationForAsync(userId, id, true, ct);
        return err ?? await EndMembershipAsync(studentUserId, id, "Removed", ct);
    }

    /// <summary>A code nobody else has.</summary>
    internal async Task<string> OrganisationCodeAsync(CancellationToken ct)
    {
        string code;
        do code = RandomCode(8);
        while (await unitOfWork.Query<EduOrganisation>().AnyAsync(x => x.JoinCode == code || x.TutorCode == code, ct));
        return code;
    }

    /// <summary>A new student or tutor code; the old one stops working. People already in stay.</summary>
    public async Task<ApiResponse<object>> NewOrganisationCodeAsync(long userId, long id, string? role, CancellationToken ct)
    {
        var (o, err) = await OrganisationForAsync(userId, id, true, ct);
        if (err is not null) return err;
        var code = await OrganisationCodeAsync(ct);
        if (role == EduOrganisationRole.Tutor) o!.TutorCode = code; else o!.JoinCode = code;
        o.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(o);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { code }, "Your new code is ready. The old one no longer works.");
    }

    public async Task<ApiResponse<object>> OrganisationJoiningAsync(long userId, long id, bool open, CancellationToken ct)
    {
        var (o, err) = await OrganisationForAsync(userId, id, true, ct);
        if (err is not null) return err;
        o!.JoiningOpen = open;
        o.DateUpdated = DateTime.UtcNow;
        unitOfWork.Update(o);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { joiningOpen = open }, open ? "Your codes work again" : "Your codes are paused. Everyone already in stays.");
    }

    // ---------------------------------------------------------------- tutors and invitations

    /// <summary>
    /// Emails a personal link to each address. Any tutor can invite students; only the owner invites tutors. Inviting someone
    /// again sends a fresh link. Says how many went out and which addresses didn't, never whether one has an account.
    /// </summary>
    public async Task<ApiResponse<object>> InviteToOrganisationAsync(long userId, long id, InviteToEduOrganisationRequest r, CancellationToken ct)
    {
        var role = r.Role == EduOrganisationRole.Tutor ? EduOrganisationRole.Tutor : EduOrganisationRole.Student;
        var (o, err) = await OrganisationForAsync(userId, id, role == EduOrganisationRole.Tutor, ct);
        if (err is not null) return err;
        var typed = (r.Emails ?? []).Select(x => (x ?? "").Trim().ToLowerInvariant()).Where(x => x.Length > 0).Distinct().ToList();
        if (typed.Count == 0) return Bad("Enter at least one email address");
        if (typed.Count > InvitesAtOnce) return Bad($"Invite up to {InvitesAtOnce} people at a time");
        var bad = typed.Where(x => !IsEmail(x)).ToList();
        var good = typed.Except(bad).ToList();
        if (good.Count == 0) return Bad(bad.Count == 1 ? $"{bad[0]} isn't an email address" : "None of those are email addresses");

        var now = DateTime.UtcNow;
        var invites = unitOfWork.Query<EduOrganisationInvite>().Where(x => x.OrganisationId == id);
        // Cancelled ones count too, or cancelling would get around the limit.
        var sentToday = await invites.CountAsync(x => x.SentAtUtc >= DayStartUtc(), ct);
        if (sentToday + good.Count > InvitesPerDay)
            return Fail(StatusCodes.Status429TooManyRequests, $"You can send up to {InvitesPerDay} invitations a day, and you have {Math.Max(0, InvitesPerDay - sentToday)} left. Share your code or link instead.", "TooMany");
        var have = await invites.Where(x => !x.IsDeleted && x.Role == role && good.Contains(x.Email)).ToDictionaryAsync(x => x.Email, ct);
        var sender = await unitOfWork.Query<User>().Where(x => x.Id == userId).Select(x => x.FullName).FirstAsync(ct);
        var send = new List<EduOrganisationInvite>();
        var recent = new List<string>();
        foreach (var email in good)
        {
            var i = have.GetValueOrDefault(email);
            // Not twice in ten minutes: these go to people who may not know the organisation.
            if (i is not null && i.SentAtUtc > now.AddMinutes(-10)) { recent.Add(email); continue; }
            var isNew = i is null;
            i ??= new EduOrganisationInvite { OrganisationId = id, Email = email, Role = role, IsActive = true, CreatedBy = userId.ToString(), DateCreated = now };
            i.Token = RandomCode(32);
            i.SentAtUtc = now;
            i.ExpiresAtUtc = now + InviteLife;
            i.AcceptedAtUtc = null;
            i.DateUpdated = now;
            if (isNew) await unitOfWork.CreateAsync(i, ct); else unitOfWork.Update(i);
            send.Add(i);
        }
        try { await unitOfWork.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (IsDuplicate(ex)) { return Bad("Those invitations are already being sent"); } // Send tapped twice
        foreach (var i in send) QueueInvite(o!, i, sender, userId);
        return Ok(new { sent = send.Count, notEmails = bad, justSent = recent },
            send.Count == 0 ? "They were invited a few minutes ago" : $"Invited {send.Count} {(send.Count == 1 ? "person" : "people")}. Each link works for 14 days.");
    }

    private static bool IsEmail(string x) => x.Length <= 256 && MailAddress.TryCreate(x, out var m) && m.Address == x && m.Host.Contains('.') && !m.Host.EndsWith('.');

    public async Task<ApiResponse<object>> CancelInviteAsync(long userId, long id, long inviteId, CancellationToken ct)
    {
        var (o, err) = await OrganisationForAsync(userId, id, false, ct);
        if (err is not null) return err;
        var i = await unitOfWork.Query<EduOrganisationInvite>().FirstOrDefaultAsync(x => x.Id == inviteId && x.OrganisationId == id && !x.IsDeleted, ct);
        if (i is null || (i.Role == EduOrganisationRole.Tutor && o!.OwnerUserId != userId)) return NotFound("Invitation");
        i.IsDeleted = true;
        i.DateDeleted = DateTime.UtcNow;
        unitOfWork.Update(i);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { removed = true }, "Invitation cancelled");
    }

    /// <summary>The owner lets in a tutor who used the tutor code.</summary>
    public async Task<ApiResponse<object>> ApproveOrganisationStaffAsync(long userId, long id, long staffId, CancellationToken ct)
    {
        var (o, err) = await OrganisationForAsync(userId, id, true, ct);
        if (err is not null) return err;
        var s = await AllOrganisationStaff.FirstOrDefaultAsync(x => x.Id == staffId && x.OrganisationId == id, ct);
        if (s is null) return NotFound("Tutor");
        if (s.ApprovedAtUtc is null)
        {
            s.ApprovedAtUtc = DateTime.UtcNow;
            s.DateUpdated = DateTime.UtcNow;
            unitOfWork.Update(s);
            await unitOfWork.SaveChangesAsync(ct);
            await QueueTutorLetInAsync(o!, s.UserId, ct);
        }
        return Ok(new { approved = true }, "They're on your team");
    }

    /// <summary>Takes a tutor off the team, or turns down one who's waiting.</summary>
    public async Task<ApiResponse<object>> RemoveOrganisationStaffAsync(long userId, long id, long staffId, CancellationToken ct)
    {
        var (_, err) = await OrganisationForAsync(userId, id, true, ct);
        if (err is not null) return err;
        var s = await AllOrganisationStaff.FirstOrDefaultAsync(x => x.Id == staffId && x.OrganisationId == id, ct);
        if (s is null) return NotFound("Tutor");
        s.IsDeleted = true;
        s.DateDeleted = DateTime.UtcNow;
        unitOfWork.Update(s);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { removed = true }, "Removed");
    }

    private async Task<(EduOrganisationInvite? Invite, EduOrganisation? Org)> FindInviteAsync(string token, CancellationToken ct)
    {
        if (token.Length is < 16 or > 64 || !(await GetConfigAsync(ct)).Features.Organisations) return (null, null);
        var i = await unitOfWork.Query<EduOrganisationInvite>().FirstOrDefaultAsync(x => x.Token == token && !x.IsDeleted, ct);
        // Used once: someone taken off the team can't let themselves back in with the old email.
        if (i is null || i.AcceptedAtUtc is not null || i.ExpiresAtUtc <= DateTime.UtcNow) return (null, null);
        var o = await Organisations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == i.OrganisationId && x.Status == EduOrganisationStatus.Approved, ct);
        return o is null ? (null, null) : (i, o);
    }

    private static ApiResponse<object> BadInvite() =>
        Fail(StatusCodes.Status404NotFound, "This invitation has been used, cancelled or has expired. Ask for a new one.", "NotFound");

    /// <summary>What an invitation is for. The address is partly hidden: whoever opens the link may not be who it was sent to.</summary>
    public async Task<ApiResponse<object>> InviteAsync(string token, CancellationToken ct)
    {
        var (i, o) = await FindInviteAsync(token, ct);
        if (i is null) return BadInvite();
        return Ok(new { o!.Id, o.Name, o.Type, o.State, o.Country, i.Role, referralCode = i.Role == EduOrganisationRole.Tutor ? null : await OrganisationReferralCodeAsync(o, ct), email = i.Email[..1] + "•••" + i.Email[i.Email.IndexOf('@')..] });
    }

    public async Task<ApiResponse<object>> AcceptInviteAsync(long userId, string token, bool agreed, CancellationToken ct)
    {
        var (ctx, err) = await OpenAsync(userId, ct);
        if (err is not null) return err;
        var (i, o) = await FindInviteAsync(token, ct);
        if (i is null) return BadInvite();
        var tutor = i.Role == EduOrganisationRole.Tutor;
        // A student gains nothing by using someone else's link that the class code wouldn't give them; a tutor would see students' scores.
        if (tutor && !string.Equals(ctx!.User.EmailAddress?.Trim(), i.Email, StringComparison.OrdinalIgnoreCase))
            return Fail(StatusCodes.Status403Forbidden, "This invitation was sent to a different email. Sign in with that address to accept it.", "WrongEmail");
        var joined = tutor ? await JoinAsTutorAsync(ctx!, o!, approved: true, ct) : await JoinAsStudentAsync(ctx!, o!, agreed, ct);
        if (joined.StatusCode != StatusCodes.Status200OK) return joined;
        i.AcceptedAtUtc = DateTime.UtcNow;
        unitOfWork.Update(i);
        await unitOfWork.SaveChangesAsync(ct);
        return joined;
    }

    // ---------------------------------------------------------------- emails

    private string AccountFooter(string why) =>
        Enc(why) + $"<br /><a href=\"{Enc(EduBase() + "/account")}\" style=\"color:#17142B;font-weight:700\">Your account</a>";

    private void QueueOrganisationReceived(EduOrganisation o, User owner) => TryEmail(owner.Id, "edu-organisation-received", () =>
        EmailTemplates.EduNotice(owner.EmailAddress, owner.FullName,
            subject: $"We've received {o.Name}'s registration",
            eyebrow: "Organisation", heading: "We've got your registration",
            intro: $"Thank you for registering {o.Name} on AutVent Edu. We check every organisation before students can join it, and may call the number you gave us.",
            bodyHtml: ChildBlock("What happens next", ["We check your details and email you the answer.", "Once approved, you get a code and link to share with your students.", "You'll see who's practising, mock scores and the subjects that need work."]),
            ctaLabel: "See your registration", ctaLink: $"{EduBase()}/organisation",
            footerHtml: AccountFooter("You're getting this because you registered an organisation on AutVent Edu."), kind: "edu-organisation-received", options: emailOptions));

    private void QueueInvite(EduOrganisation o, EduOrganisationInvite i, string sender, long senderId)
    {
        var tutor = i.Role == EduOrganisationRole.Tutor;
        TryEmail(senderId, "edu-organisation-invite", () => EmailTemplates.EduNotice(i.Email, "there",
            subject: $"{o.Name} invited you to AutVent Edu",
            eyebrow: "Invitation", heading: tutor ? $"Teach with {o.Name}" : $"Join {o.Name}",
            intro: tutor
                ? $"{sender} invited you to {o.Name}'s team on AutVent Edu, where you can run courses, message students and see how they're doing."
                : $"{sender} invited you to join {o.Name} on AutVent Edu, where you practise for your exams, sit mocks and take {o.Name}'s own courses.",
            bodyHtml: ChildBlock("Before you accept", [
                tutor ? $"Sign in or create a free account with this email address, {i.Email}." : "Sign in or create a free student account.",
                tutor ? "You don't need to apply to AutVent as a tutor." : $"You'll be shown what {o.Name} can see, and you can leave at any time.",
                "The link works once, for 14 days."]),
            ctaLabel: "See the invitation", ctaLink: $"{EduBase()}/invite/{i.Token}",
            footerHtml: Enc("If you weren't expecting this, you can ignore it. Nothing changes unless you accept."), kind: "edu-organisation-invite", options: emailOptions));
    }

    private async Task QueueTutorWaitingAsync(EduOrganisation o, User tutor, CancellationToken ct)
    {
        var owner = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == o.OwnerUserId && !x.IsDeleted, ct);
        if (owner is null) return;
        TryEmail(owner.Id, "edu-organisation-tutor-waiting", () => EmailTemplates.EduNotice(owner.EmailAddress, owner.FullName,
            subject: $"{tutor.FullName} wants to join {o.Name}'s team",
            eyebrow: "Your team", heading: "A tutor is waiting for you",
            intro: $"{tutor.FullName} used your tutor code. They can't see anything until you let them in.",
            bodyHtml: ChildBlock(tutor.FullName, [tutor.EmailAddress, "Only let in people you know: tutors see your students' names and scores, and can message them."]),
            ctaLabel: "Review your team", ctaLink: $"{EduBase()}/organisation?tab=team",
            footerHtml: AccountFooter("You're getting this because you run an organisation on AutVent Edu."), kind: "edu-organisation-tutor-waiting", options: emailOptions));
    }

    private async Task QueueTutorLetInAsync(EduOrganisation o, long tutorUserId, CancellationToken ct)
    {
        var tutor = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == tutorUserId && !x.IsDeleted, ct);
        if (tutor is null) return;
        TryEmail(tutor.Id, "edu-organisation-tutor-in", () => EmailTemplates.EduNotice(tutor.EmailAddress, tutor.FullName,
            subject: $"You're on {o.Name}'s team",
            eyebrow: o.Name, heading: "You're in",
            intro: $"{o.Name} let you in. You can now run its courses, message its students and see how they're doing.", bodyHtml: "",
            ctaLabel: $"Open {o.Name}", ctaLink: $"{EduBase()}/organisation?id={o.Id}",
            footerHtml: AccountFooter("You're getting this because you asked to join an organisation on AutVent Edu."), kind: "edu-organisation-tutor-in", options: emailOptions));
    }

    /// <summary>Tells the owner AutVent approved (or didn't approve) their organisation.</summary>
    internal async Task QueueOrganisationDecisionAsync(EduOrganisation o, CancellationToken ct)
    {
        if (o.Status is not (EduOrganisationStatus.Approved or EduOrganisationStatus.Rejected)) return;
        var owner = await unitOfWork.Query<User>().FirstOrDefaultAsync(x => x.Id == o.OwnerUserId && !x.IsDeleted, ct);
        if (owner is null) return;
        var footer = AccountFooter("You're getting this because you registered an organisation on AutVent Edu.");
        TryEmail(owner.Id, "edu-organisation-decision", () => o.Status == EduOrganisationStatus.Approved
            ? EmailTemplates.EduNotice(owner.EmailAddress, owner.FullName,
                subject: $"{o.Name} is approved on AutVent Edu",
                eyebrow: "Organisation", heading: "You're approved",
                intro: $"{o.Name} is ready. Share your code with your students so they can join.",
                bodyHtml: ChildBlock($"Your code: {o.JoinCode}", [$"Or send them this link: {EduBase()}/join/{o.JoinCode}", "Each student keeps their own account and agrees to share their scores with you.", "Invite your tutors from your organisation page. They don't need to apply to AutVent."]),
                ctaLabel: "Open your organisation", ctaLink: $"{EduBase()}/organisation",
                footerHtml: footer, kind: "edu-organisation-approved", options: emailOptions)
            : EmailTemplates.EduNotice(owner.EmailAddress, owner.FullName,
                subject: "About your organisation's registration",
                eyebrow: "Organisation", heading: "Your registration needs a few changes",
                intro: $"Thank you for registering {o.Name}. We couldn't approve it this time, but you can update the details and send it again.",
                bodyHtml: string.IsNullOrWhiteSpace(o.ReviewNote) ? "" : ChildBlock("What we need", o.ReviewNote.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
                ctaLabel: "Update your details", ctaLink: $"{EduBase()}/organisation",
                footerHtml: footer, kind: "edu-organisation-rejected", options: emailOptions));
    }

    /// <summary>An email never holds up or undoes what was just saved.</summary>
    private void TryEmail(long userId, string kind, Func<Common.Email.EmailMessage> build)
    {
        try
        {
            var message = build();
            if (!string.IsNullOrWhiteSpace(message.To)) Queue(message, userId);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Edu email {Kind} for user {UserId} could not be made.", kind, userId); }
    }
}
