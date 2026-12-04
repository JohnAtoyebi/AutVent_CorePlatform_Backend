using AutVent.CorePlatform.Domain.Entities;
using AutVent.CorePlatform.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AutVent.CorePlatform.Api.Services;

public sealed class PermissionSeeder(IUnitOfWork unitOfWork)
{
    private const string SystemActor = "system";

    // (Name, Description, Group)
    private static readonly (string Name, string Description, string Group)[] DefaultPermissions =
    [
        // Dashboard
        ("dashboard.view",              "View dashboard",                                   "Dashboard"),

        // Reports
        ("reports.view",                "View reports and analytics",                       "Reports"),
        ("reports.export",              "Export reports",                                   "Reports"),

        // Inventory
        ("inventory.view",              "View inventory",                                   "Inventory"),
        ("inventory.adjust",            "Adjust stock levels",                              "Inventory"),
        ("inventory.transfer",          "Transfer stock between stores",                    "Inventory"),
        ("inventory.manage_products",   "Manage products",                                  "Inventory"),

        // POS / Sales
        ("pos.access",                  "Access point of sale",                             "POS"),
        ("pos.refunds",                 "Process refunds",                                  "POS"),
        ("pos.sales_history",           "View sales history",                               "POS"),

        // Staff
        ("staff.view",                  "View staff list",                                  "Staff"),
        ("staff.manage",                "Add and edit staff members",                       "Staff"),
        ("staff.transfer_ownership",    "Transfer business ownership",                      "Staff"),

        // Settings
        ("settings.access",             "Access business settings",                         "Settings"),
        ("settings.billing",            "Manage billing",                                   "Settings"),

        // Organization (church / NGO / association)
        ("org.view",                    "View organization records",                        "Organization"),
        ("org.create",                  "Create organization records",                      "Organization"),
        ("org.edit",                    "Edit organization records",                        "Organization"),
        ("org.delete",                  "Delete organization records",                      "Organization"),
        ("org.virtual_accounts",        "Create virtual accounts and manage bank details",  "Organization"),

        // Control plane (BackOffice*)
        ("admin.overview",              "View control-plane overview and analytics",        "ControlPlane"),
        ("admin.workspaces",            "Manage merchant workspaces",                       "ControlPlane"),
        ("admin.users",                 "Manage platform users",                            "ControlPlane"),
        ("admin.product",               "Manage product registry and modules",              "ControlPlane"),
        ("admin.plans",                 "Manage subscription plans",                        "ControlPlane"),
        ("admin.support",               "Manage support inbox",                             "ControlPlane"),
        ("admin.operators",             "Invite and manage operators",                      "ControlPlane"),
        ("admin.merchants",             "Provision merchants",                              "ControlPlane"),
        ("admin.payouts",               "Reconcile inflows and send payouts",               "ControlPlane"),
    ];

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        foreach (var (name, description, group) in DefaultPermissions)
        {
            var exists = unitOfWork.Query<Permission>()
                .Any(x => x.Name.ToLower() == name.ToLower());

            if (!exists)
            {
                await unitOfWork.CreateAsync(new Permission
                {
                    Name = name,
                    Description = description,
                    Group = group,
                    IsActive = true,
                    CreatedBy = SystemActor,
                    DateCreated = DateTime.UtcNow
                }, cancellationToken);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        await SeedOwnerRolePermissionsAsync(cancellationToken);
        await SeedBackOfficeRolePermissionsAsync(cancellationToken);
        await SeedMemberRolePermissionsAsync(cancellationToken);
    }

    // Grant the Owner role all permissions by default
    private async Task SeedOwnerRolePermissionsAsync(CancellationToken cancellationToken)
    {
        var ownerRole = await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(x => x.Name == "Owner", cancellationToken);

        if (ownerRole is null) return;

        var allPermissions = await unitOfWork.Query<Permission>()
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        await EnsureRolePermissionsAsync(ownerRole.Id, allPermissions, cancellationToken);
    }

    // Join-link members only get the dashboard. Owners can widen the role later.
    private async Task SeedMemberRolePermissionsAsync(CancellationToken cancellationToken)
    {
        var memberRole = await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(x => x.Name == "Member", cancellationToken);
        if (memberRole is null) return;

        var alreadyBound = await unitOfWork.Query<RolePermission>()
            .AnyAsync(x => x.RoleId == memberRole.Id && !x.IsDeleted, cancellationToken);
        if (alreadyBound) return;

        var ids = await unitOfWork.Query<Permission>()
            .Where(x => x.Name == "dashboard.view" && x.IsActive && !x.IsDeleted)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
        await EnsureRolePermissionsAsync(memberRole.Id, ids, cancellationToken);
    }

    private async Task SeedBackOfficeRolePermissionsAsync(CancellationToken cancellationToken)
    {
        var adminPerms = await unitOfWork.Query<Permission>()
            .Where(x => x.Group == "ControlPlane" && x.IsActive && !x.IsDeleted)
            .Select(x => new { x.Id, x.Name })
            .ToListAsync(cancellationToken);

        if (adminPerms.Count == 0) return;

        async Task Bind(string roleName, params string[] permissionNames)
        {
            var role = await unitOfWork.Query<Role>()
                .FirstOrDefaultAsync(x => x.Name == roleName, cancellationToken);
            if (role is null) return;

            var ids = adminPerms
                .Where(p => permissionNames.Contains(p.Name))
                .Select(p => p.Id)
                .ToList();
            await EnsureRolePermissionsAsync(role.Id, ids, cancellationToken);
        }

        await Bind(
            "BackOfficeAdmin",
            adminPerms.Select(p => p.Name).ToArray());

        await Bind(
            "BackOfficeSupport",
            "admin.overview",
            "admin.workspaces",
            "admin.users",
            "admin.support");

        await Bind(
            "BackOfficeAnalyst",
            "admin.overview",
            "admin.workspaces",
            "admin.plans");
    }

    private async Task EnsureRolePermissionsAsync(
        long roleId,
        IReadOnlyCollection<long> permissionIds,
        CancellationToken cancellationToken)
    {
        var existingPermissionIds = await unitOfWork.Query<RolePermission>()
            .Where(x => x.RoleId == roleId && !x.IsDeleted)
            .Select(x => x.PermissionId)
            .ToListAsync(cancellationToken);

        var missing = permissionIds.Except(existingPermissionIds).ToList();
        foreach (var permissionId in missing)
        {
            await unitOfWork.CreateAsync(new RolePermission
            {
                RoleId = roleId,
                PermissionId = permissionId,
                IsActive = true,
                CreatedBy = SystemActor,
                DateCreated = DateTime.UtcNow
            }, cancellationToken);
        }

        if (missing.Count > 0)
            await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
