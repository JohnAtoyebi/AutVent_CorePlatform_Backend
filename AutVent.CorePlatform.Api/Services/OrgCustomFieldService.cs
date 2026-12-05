using System.Globalization;
using System.Text.Json;
using AutVent.CorePlatform.Api.Common;
using AutVent.CorePlatform.Api.Common.Requests;
using AutVent.CorePlatform.Api.Common.Responses;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public interface IOrgCustomFieldService
{
    Task<ApiResponse<IReadOnlyCollection<OrgCustomFieldResponse>>> ListAsync(long userId, OrgPersonRole? role, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgCustomFieldResponse>> CreateAsync(long userId, SaveOrgCustomFieldRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<OrgCustomFieldResponse>> UpdateAsync(long userId, long id, SaveOrgCustomFieldRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> DeleteAsync(long userId, long id, CancellationToken cancellationToken = default);
}

/// <summary>
/// Extra details an organization chooses to record about its people. Removing a field hides it;
/// answers already saved on people stay in their record but are no longer shown or checked.
/// </summary>
public sealed class OrgCustomFieldService(
    IUnitOfWork unitOfWork,
    IPermissionAccessService permissionAccess,
    IAuditLogService auditLogService) : IOrgCustomFieldService
{
    public const int MaxFieldsPerList = 30;

    public async Task<ApiResponse<IReadOnlyCollection<OrgCustomFieldResponse>>> ListAsync(long userId, OrgPersonRole? role, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<IReadOnlyCollection<OrgCustomFieldResponse>>(userId, OrgPermissionNames.View, cancellationToken);
        if (error is not null) return error;

        var fields = await unitOfWork.Query<OrgCustomField>()
            .Where(x => x.BusinessId == business.Id && !x.IsDeleted && (role == null || x.AppliesTo == role))
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        return ApiResponse<IReadOnlyCollection<OrgCustomFieldResponse>>.Ok(fields.Select(Map).ToList());
    }

    public async Task<ApiResponse<OrgCustomFieldResponse>> CreateAsync(long userId, SaveOrgCustomFieldRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<OrgCustomFieldResponse>(userId, OrgPermissionNames.Create, cancellationToken);
        if (error is not null) return error;

        var invalid = Validate<OrgCustomFieldResponse>(request);
        if (invalid is not null) return invalid;

        var count = await unitOfWork.Query<OrgCustomField>()
            .CountAsync(x => x.BusinessId == business.Id && !x.IsDeleted && x.AppliesTo == request.AppliesTo, cancellationToken);
        if (count >= MaxFieldsPerList)
        {
            return Invalid<OrgCustomFieldResponse>("Label", $"A list can have up to {MaxFieldsPerList} custom fields.");
        }

        var field = new OrgCustomField
        {
            BusinessId = business.Id,
            SortOrder = request.SortOrder == 0 ? count + 1 : request.SortOrder,
            IsActive = true,
            CreatedBy = userId.ToString(CultureInfo.InvariantCulture),
            DateCreated = DateTime.UtcNow
        };
        Apply(field, request);
        await unitOfWork.CreateAsync(field, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(userId, AuditAction.OrgEntityCreated, nameof(OrgCustomField),
            $"Custom field '{field.Label}' added.", businessId: business.Id, entityId: field.Id, cancellationToken: cancellationToken);
        return ApiResponse<OrgCustomFieldResponse>.Created(Map(field), "Field added");
    }

    public async Task<ApiResponse<OrgCustomFieldResponse>> UpdateAsync(long userId, long id, SaveOrgCustomFieldRequest request, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<OrgCustomFieldResponse>(userId, OrgPermissionNames.Edit, cancellationToken);
        if (error is not null) return error;

        var field = await unitOfWork.Query<OrgCustomField>()
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (field is null) return NotFound<OrgCustomFieldResponse>();

        var invalid = Validate<OrgCustomFieldResponse>(request);
        if (invalid is not null) return invalid;

        // A field keeps the list it was made for; its answers belong to those people.
        var appliesTo = field.AppliesTo;
        Apply(field, request);
        field.AppliesTo = appliesTo;
        if (request.SortOrder != 0) field.SortOrder = request.SortOrder;
        field.DateUpdated = DateTime.UtcNow;
        field.UpdatedBy = userId.ToString(CultureInfo.InvariantCulture);
        unitOfWork.Update(field);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(userId, AuditAction.OrgEntityUpdated, nameof(OrgCustomField),
            $"Custom field '{field.Label}' updated.", businessId: business.Id, entityId: field.Id, cancellationToken: cancellationToken);
        return ApiResponse<OrgCustomFieldResponse>.Ok(Map(field), "Field updated");
    }

    public async Task<ApiResponse<object>> DeleteAsync(long userId, long id, CancellationToken cancellationToken = default)
    {
        var (business, error) = await ResolveAsync<object>(userId, OrgPermissionNames.Delete, cancellationToken);
        if (error is not null) return error;

        var field = await unitOfWork.Query<OrgCustomField>()
            .FirstOrDefaultAsync(x => x.Id == id && x.BusinessId == business.Id && !x.IsDeleted, cancellationToken);
        if (field is null) return NotFound<object>();

        field.IsDeleted = true;
        field.DateDeleted = DateTime.UtcNow;
        field.IsActive = false;
        field.DateUpdated = DateTime.UtcNow;
        field.UpdatedBy = userId.ToString(CultureInfo.InvariantCulture);
        unitOfWork.Update(field);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        await auditLogService.LogAsync(userId, AuditAction.OrgEntityDeleted, nameof(OrgCustomField),
            $"Custom field '{field.Label}' removed.", businessId: business.Id, entityId: field.Id, cancellationToken: cancellationToken);
        return ApiResponse<object>.Ok(new { id }, "Field removed");
    }

    // ── Answers on people ─────────────────────────────────────────────────────

    /// <summary>
    /// Checks answers against the list's fields and returns the JSON to store. Unknown keys are
    /// dropped, empty answers are removed, and required fields must be filled when answers are
    /// sent. Answers for fields that were removed are kept as they were.
    /// </summary>
    public static async Task<(string? Json, string? Error)> ResolveAnswersAsync(
        IUnitOfWork unitOfWork,
        long businessId,
        OrgPersonRole role,
        IReadOnlyDictionary<string, string?>? answers,
        string? existingJson,
        CancellationToken cancellationToken)
    {
        var fields = await unitOfWork.Query<OrgCustomField>()
            .Where(x => x.BusinessId == businessId && !x.IsDeleted && x.AppliesTo == role)
            .ToListAsync(cancellationToken);

        var stored = Read(existingJson);
        // Nothing sent (bulk add, import, join links): keep what's there. Required fields are
        // enforced on the person form, which always sends its answers.
        if (answers is null) return (existingJson, null);

        var activeIds = fields.Select(f => f.Id.ToString(CultureInfo.InvariantCulture)).ToHashSet();
        // Keep answers to fields that no longer exist (or belong to another list); replace the rest.
        var result = stored.Where(kv => !activeIds.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);

        foreach (var field in fields)
        {
            var key = field.Id.ToString(CultureInfo.InvariantCulture);
            answers.TryGetValue(key, out var raw);
            var value = raw?.Trim();
            if (string.IsNullOrEmpty(value))
            {
                if (field.Required) return (null, $"Fill in {field.Label}.");
                continue;
            }
            if (value.Length > 500) return (null, $"{field.Label} is too long (500 characters at most).");

            switch (field.Kind)
            {
                case OrgCustomFieldKind.Number:
                    if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
                        return (null, $"{field.Label} must be a number.");
                    value = number.ToString(CultureInfo.InvariantCulture);
                    break;
                case OrgCustomFieldKind.Date:
                    if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                        return (null, $"{field.Label} must be a date.");
                    value = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    break;
                case OrgCustomFieldKind.YesNo:
                    var yes = value.Equals("yes", StringComparison.OrdinalIgnoreCase) || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                    var no = value.Equals("no", StringComparison.OrdinalIgnoreCase) || value.Equals("false", StringComparison.OrdinalIgnoreCase);
                    if (!yes && !no) return (null, $"{field.Label} must be Yes or No.");
                    value = yes ? "Yes" : "No";
                    break;
                case OrgCustomFieldKind.Select:
                    var match = SplitOptions(field.Options).FirstOrDefault(o => o.Equals(value, StringComparison.OrdinalIgnoreCase));
                    if (match is null) return (null, $"Pick one of the options for {field.Label}.");
                    value = match;
                    break;
            }
            result[key] = value;
        }

        return (result.Count == 0 ? null : JsonSerializer.Serialize(result), null);
    }

    public static Dictionary<string, string> Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static IReadOnlyList<string> SplitOptions(string? options) =>
        (options ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    private static void Apply(OrgCustomField field, SaveOrgCustomFieldRequest request)
    {
        field.AppliesTo = request.AppliesTo;
        field.Label = request.Label.Trim();
        field.Kind = request.Kind;
        field.Required = request.Required;
        field.Options = request.Kind == OrgCustomFieldKind.Select
            ? string.Join('\n', CleanOptions(request.Options))
            : null;
    }

    private static List<string> CleanOptions(IEnumerable<string>? options) =>
        (options ?? [])
            .Select(o => o.Trim())
            .Where(o => o.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static ApiResponse<T>? Validate<T>(SaveOrgCustomFieldRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Label)) return Invalid<T>("Label", "Give the field a name, e.g. \"Next of kin\".");
        if (!Enum.IsDefined(request.Kind)) return Invalid<T>("Kind", "Pick a type of answer.");
        if (!Enum.IsDefined(request.AppliesTo)) return Invalid<T>("AppliesTo", "Pick which list the field is for.");
        if (request.Kind == OrgCustomFieldKind.Select)
        {
            var options = CleanOptions(request.Options);
            if (options.Count < 2) return Invalid<T>("Options", "Give at least two options to choose from.");
            if (options.Count > 50 || options.Any(o => o.Length > 100)) return Invalid<T>("Options", "Use up to 50 options of 100 characters each.");
        }
        return null;
    }

    private static OrgCustomFieldResponse Map(OrgCustomField x) => new()
    {
        Id = x.Id,
        AppliesTo = x.AppliesTo,
        Label = x.Label,
        Kind = x.Kind,
        Options = SplitOptions(x.Options),
        Required = x.Required,
        SortOrder = x.SortOrder
    };

    private async Task<(Business Business, ApiResponse<T>? Error)> ResolveAsync<T>(long userId, string permission, CancellationToken cancellationToken)
    {
        var business = await permissionAccess.ResolveBusinessAsync(userId, cancellationToken);
        if (business is null)
        {
            return (null!, ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Workspace not found",
                [new ApiError("BusinessNotFound", "No workspace for this user", null)]));
        }
        if (!await permissionAccess.HasPermissionAsync(userId, business.Id, permission, cancellationToken))
        {
            return (null!, ApiResponse<T>.Failed(StatusCodes.Status403Forbidden, "Permission denied",
                [new ApiError("PermissionDenied", $"Missing permission: {permission}", "permission")]));
        }
        return (business, null);
    }

    private static ApiResponse<T> Invalid<T>(string field, string message) =>
        ApiResponse<T>.Failed(StatusCodes.Status400BadRequest, message, [new ApiError("ValidationFailed", message, field)]);

    private static ApiResponse<T> NotFound<T>() =>
        ApiResponse<T>.Failed(StatusCodes.Status404NotFound, "Field not found", [new ApiError("NotFound", "Custom field was not found", "id")]);
}
