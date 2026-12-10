using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using static AutVent.CorePlatform.Api.Services.School.SchoolService;

namespace AutVent.CorePlatform.Api.Services.School;

/// <summary>AutVent admin's view of every school, and the switches only AutVent controls.</summary>
public sealed class AdminSchoolService(IUnitOfWork unitOfWork, SchoolService school, IOptions<SchoolOptions> options)
{
    public async Task<ApiResponse<object>> ListAsync(string? search, CancellationToken ct)
    {
        var q = unitOfWork.Query<Business>().Where(x => x.OrganizationType == OrganizationType.School && !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(x => x.BusinessName.ToLower().Contains(s) || (x.Email != null && x.Email.ToLower().Contains(s)));
        }
        var schools = await q.OrderByDescending(x => x.Id).Take(200)
            .Select(x => new { x.Id, x.BusinessName, x.Email, x.DateCreated, x.DateSuspended, x.RestrictedUntil, x.PaystackSubaccountCode, owner = x.User.FullName })
            .ToListAsync(ct);
        var ids = schools.Select(x => x.Id).ToList();

        var profiles = await unitOfWork.Query<SchoolProfile>().Where(x => ids.Contains(x.BusinessId)).ToListAsync(ct);
        var students = await CountBy<SchoolStudent>(ids, x => !x.IsDeleted && x.Status == "Active", ct);
        var classes = await CountBy<SchoolClass>(ids, x => !x.IsDeleted, ct);
        var campuses = await CountBy<SchoolCampus>(ids, x => !x.IsDeleted, ct);
        var staff = await unitOfWork.Query<Staff>().Where(x => ids.Contains(x.BusinessId) && !x.IsDeleted)
            .GroupBy(x => x.BusinessId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var parents = await unitOfWork.Query<SchoolGuardian>().Where(x => ids.Contains(x.BusinessId) && !x.IsDeleted && x.UserId != null)
            .GroupBy(x => x.BusinessId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var online = await unitOfWork.Query<SchoolFeePayment>().Where(x => ids.Contains(x.BusinessId) && !x.IsDeleted && x.Status == "Paid" && x.Channel == "Online")
            .GroupBy(x => x.BusinessId).Select(g => new { g.Key, amount = g.Sum(p => p.Amount), fee = g.Sum(p => p.AutVentFee), n = g.Count() })
            .ToDictionaryAsync(x => x.Key, ct);
        var pending = await unitOfWork.Query<SchoolAssessment>().Where(x => ids.Contains(x.BusinessId) && !x.IsDeleted && x.Status == SchoolApprovalStatus.Pending)
            .GroupBy(x => x.BusinessId).Select(g => new { g.Key, n = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);

        var rows = schools.Select(b =>
        {
            var p = profiles.FirstOrDefault(x => x.BusinessId == b.Id);
            var o = online.GetValueOrDefault(b.Id);
            return new
            {
                businessId = b.Id, b.BusinessName, b.Email, b.owner, b.DateCreated,
                suspended = b.DateSuspended != null && (b.RestrictedUntil == null || b.RestrictedUntil > DateTime.UtcNow),
                setUp = p is not null, institutionType = p?.InstitutionType, configured = p?.IsConfigured ?? false,
                students = students.GetValueOrDefault(b.Id), staff = staff.GetValueOrDefault(b.Id),
                classes = classes.GetValueOrDefault(b.Id), campuses = campuses.GetValueOrDefault(b.Id),
                portalParents = parents.GetValueOrDefault(b.Id),
                onlineFees = new { count = o?.n ?? 0, amount = o?.amount ?? 0, autventFees = o?.fee ?? 0 },
                pendingAssessments = pending.GetValueOrDefault(b.Id),
                settlementReady = !string.IsNullOrEmpty(b.PaystackSubaccountCode),
                lockedFeatures = p is null ? [] : Read<List<string>>(p.AdminLockedFeaturesJson) ?? [],
                feePercent = p is null ? options.Value.FeePercent : school.FeePercent(p),
                feePercentOverride = p?.FeePercentOverride,
            };
        }).ToList();

        return Ok(new
        {
            schools = rows,
            totals = new
            {
                schools = rows.Count, students = rows.Sum(x => x.students), staff = rows.Sum(x => x.staff),
                onlineFees = rows.Sum(x => x.onlineFees.amount), autventFees = rows.Sum(x => x.onlineFees.autventFees),
                tutorialCentres = rows.Count(x => x.institutionType == "TutorialCentre")
            },
            defaults = new { options.Value.FeePercent, options.Value.FeeCapNaira },
            featureKeys = FeatureKeys
        });
    }

    private async Task<Dictionary<long, int>> CountBy<T>(List<long> ids, System.Linq.Expressions.Expression<Func<T, bool>> where, CancellationToken ct) where T : BaseEntity =>
        await unitOfWork.Query<T>().Where(where)
            .Where(x => ids.Contains(EF.Property<long>(x, "BusinessId")))
            .GroupBy(x => EF.Property<long>(x, "BusinessId"))
            .Select(g => new { g.Key, n = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.n, ct);

    public async Task<ApiResponse<object>> DetailAsync(long businessId, CancellationToken ct)
    {
        var b = await unitOfWork.Query<Business>().Include(x => x.User)
            .FirstOrDefaultAsync(x => x.Id == businessId && x.OrganizationType == OrganizationType.School && !x.IsDeleted, ct);
        if (b is null) return NotFound("School");
        var p = await school.EnsureProfileAsync(b, ct);
        var campuses = await unitOfWork.Query<SchoolCampus>().Where(x => x.BusinessId == b.Id && !x.IsDeleted).Select(x => new { x.Id, x.Name, x.IsMain }).ToListAsync(ct);
        var payments = await unitOfWork.Query<SchoolFeePayment>().Where(x => x.BusinessId == b.Id && !x.IsDeleted)
            .OrderByDescending(x => x.Id).Take(20)
            .Select(x => new { x.Id, x.Reference, x.Amount, x.AutVentFee, x.Channel, x.Status, x.PaidAtUtc, x.PayerName }).ToListAsync(ct);
        var approvals = await unitOfWork.Query<SchoolApprovalAction>().Where(x => x.BusinessId == b.Id && !x.IsDeleted)
            .OrderByDescending(x => x.Id).Take(20)
            .Select(x => new { x.ItemType, x.ItemId, x.Decision, x.ActorName, x.RoleName, x.Comment, at = x.DateCreated }).ToListAsync(ct);
        var payroll = await unitOfWork.Query<SchoolPayrollRun>().Where(x => x.BusinessId == b.Id && !x.IsDeleted)
            .OrderByDescending(x => x.Month).Take(6).Select(x => new { x.Month, x.Status, x.TotalNet, x.PaidAtUtc }).ToListAsync(ct);
        var schoolFeatures = Read<Dictionary<string, bool>>(p.FeaturesJson) ?? [];
        var locked = Read<List<string>>(p.AdminLockedFeaturesJson) ?? [];
        return Ok(new
        {
            businessId = b.Id, b.BusinessName, b.Email, owner = b.User.FullName, ownerEmail = b.User.EmailAddress,
            profile = new { p.InstitutionType, p.TermLabel, p.TermsPerSession, p.CurrentSession, p.CurrentTerm, p.IsConfigured, levels = Read<List<string>>(p.ClassLevelsJson) ?? [] },
            approvalChains = Chains(p),
            features = FeatureKeys.Select(k => new
            {
                key = k,
                schoolOn = !schoolFeatures.TryGetValue(k, out var on) || on,
                locked = locked.Contains(k, StringComparer.OrdinalIgnoreCase),
                effective = FeatureOn(p, k)
            }),
            feePercent = school.FeePercent(p), p.FeePercentOverride,
            defaults = new { options.Value.FeePercent, options.Value.FeeCapNaira },
            settlementReady = !string.IsNullOrEmpty(b.PaystackSubaccountCode),
            campuses, payments, approvals, payroll
        });
    }

    public async Task<ApiResponse<object>> SaveControlsAsync(long businessId, long adminUserId, SaveSchoolAdminControlsRequest r, CancellationToken ct)
    {
        var b = await unitOfWork.Query<Business>()
            .FirstOrDefaultAsync(x => x.Id == businessId && x.OrganizationType == OrganizationType.School && !x.IsDeleted, ct);
        if (b is null) return NotFound("School");
        var p = await school.EnsureProfileAsync(b, ct);
        if (r.LockedFeatures is not null)
        {
            var unknown = r.LockedFeatures.Where(k => !FeatureKeys.Contains(k)).ToList();
            if (unknown.Count > 0) return Bad($"Unknown feature: {string.Join(", ", unknown)}");
            p.AdminLockedFeaturesJson = Write(r.LockedFeatures.Distinct().ToList());
        }
        if (r.ClearFeeOverride) p.FeePercentOverride = null;
        else if (r.FeePercentOverride is { } pct)
        {
            if (pct < 0 || pct > 10) return Bad("The fee has to be between 0% and 10%");
            p.FeePercentOverride = Math.Round(pct, 2);
        }
        p.DateUpdated = DateTime.UtcNow;
        p.UpdatedBy = $"admin:{adminUserId}";
        unitOfWork.Update(p);
        await unitOfWork.SaveChangesAsync(ct);
        return Ok(new { businessId, lockedFeatures = Read<List<string>>(p.AdminLockedFeaturesJson), p.FeePercentOverride }, "School controls saved");
    }
}
