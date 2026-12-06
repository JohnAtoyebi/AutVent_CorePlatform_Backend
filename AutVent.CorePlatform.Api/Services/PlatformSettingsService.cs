using System.Text.Json;
using System.Text.Json.Nodes;
using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Domain.Enums;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

/// <summary>What the rest of the API needs from the admin's product settings.</summary>
public sealed record PlatformConfig(
    IReadOnlySet<OrganizationType> OfferedTypes,
    IReadOnlySet<OrganizationType> BillingHiddenTypes,
    int TrialDays,
    string MaintenanceMessage);

public interface IPlatformSettingsService
{
    /// <summary>The settings in force: what the admin saved, or the defaults.</summary>
    Task<PlatformConfig> GetConfigAsync(CancellationToken cancellationToken = default);

    /// <summary>The admin portal's own JSON for a key, as it saved it; null if never saved.</summary>
    Task<JsonNode?> GetRawAsync(string key, CancellationToken cancellationToken = default);

    Task SaveRawAsync(string key, JsonNode value, long actorUserId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Platform-wide settings the admin portal edits: which workspace types are offered, where billing is
/// hidden, trial length and the maintenance message. The admin portal owns the JSON shape; this reads
/// the few fields the API acts on.
/// </summary>
public sealed class PlatformSettingsService(IUnitOfWork unitOfWork) : IPlatformSettingsService
{
    public const string ProductRegistryKey = "product-registry";
    public const string PreferencesKey = "platform-prefs";

    /// <summary>What AutVent shipped with, used until an admin saves something.</summary>
    public static readonly PlatformConfig Defaults = new(
        new HashSet<OrganizationType> { OrganizationType.Company, OrganizationType.Ngo, OrganizationType.Association, OrganizationType.Church },
        new HashSet<OrganizationType> { OrganizationType.School },
        30,
        string.Empty);

    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);
    private static readonly object CacheLock = new();
    private static (PlatformConfig Config, DateTime At)? cached;

    public static readonly string[] AllowedKeys = [ProductRegistryKey, PreferencesKey];

    public async Task<PlatformConfig> GetConfigAsync(CancellationToken cancellationToken = default)
    {
        lock (CacheLock)
        {
            if (cached is { } hit && DateTime.UtcNow - hit.At < CacheFor) return hit.Config;
        }

        var rows = await unitOfWork.Query<PlatformSetting>()
            .AsNoTracking()
            .Where(x => !x.IsDeleted && AllowedKeys.Contains(x.Key))
            .Select(x => new { x.Key, x.ValueJson })
            .ToListAsync(cancellationToken);

        var config = Build(
            Parse(rows.FirstOrDefault(r => r.Key == ProductRegistryKey)?.ValueJson),
            Parse(rows.FirstOrDefault(r => r.Key == PreferencesKey)?.ValueJson));

        lock (CacheLock) cached = (config, DateTime.UtcNow);
        return config;
    }

    public async Task<JsonNode?> GetRawAsync(string key, CancellationToken cancellationToken = default)
    {
        var json = await unitOfWork.Query<PlatformSetting>()
            .AsNoTracking()
            .Where(x => x.Key == key && !x.IsDeleted)
            .Select(x => x.ValueJson)
            .FirstOrDefaultAsync(cancellationToken);
        return Parse(json);
    }

    public async Task SaveRawAsync(string key, JsonNode value, long actorUserId, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var json = value.ToJsonString();
        var row = await unitOfWork.Query<PlatformSetting>().FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (row is null)
        {
            await unitOfWork.CreateAsync(new PlatformSetting
            {
                Key = key,
                ValueJson = json,
                IsActive = true,
                CreatedBy = actorUserId.ToString(),
                DateCreated = now
            }, cancellationToken);
        }
        else
        {
            row.ValueJson = json;
            row.IsDeleted = false;
            row.UpdatedBy = actorUserId.ToString();
            row.DateUpdated = now;
            unitOfWork.Update(row);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        lock (CacheLock) cached = null;
    }

    private static JsonNode? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonNode.Parse(json); }
        catch (JsonException) { return null; }
    }

    /// <summary>Reads verticals.{type}.offered / hideBilling and trialDays / maintenanceMessage; anything missing keeps its default.</summary>
    private static PlatformConfig Build(JsonNode? registry, JsonNode? prefs)
    {
        var offered = new HashSet<OrganizationType>(Defaults.OfferedTypes);
        var billingHidden = new HashSet<OrganizationType>(Defaults.BillingHiddenTypes);

        if (registry?["verticals"] is JsonObject verticals)
        {
            foreach (var (key, node) in verticals)
            {
                if (!Enum.TryParse<OrganizationType>(key, ignoreCase: true, out var type) || node is not JsonObject vertical) continue;
                if (Flag(vertical["offered"]) is { } isOffered)
                {
                    if (isOffered) offered.Add(type); else offered.Remove(type);
                }
                if (Flag(vertical["hideBilling"]) is { } hides)
                {
                    if (hides) billingHidden.Add(type); else billingHidden.Remove(type);
                }
            }
        }

        var trialDays = Defaults.TrialDays;
        if (prefs?["trialDays"] is JsonValue days && days.TryGetValue<int>(out var parsedDays))
            trialDays = Math.Clamp(parsedDays, 1, 365);

        var maintenance = prefs?["maintenanceMessage"] is JsonValue message && message.TryGetValue<string>(out var text)
            ? text.Trim()
            : Defaults.MaintenanceMessage;

        return new PlatformConfig(offered, billingHidden, trialDays, maintenance);
    }

    private static bool? Flag(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;
}
