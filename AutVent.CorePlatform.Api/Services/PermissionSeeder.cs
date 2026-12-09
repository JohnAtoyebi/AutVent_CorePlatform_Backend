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

        // School
        ("school.view", "View the school workspace", "School"),
        ("school.manage", "Run the school: settings, classes, students, staff", "School"),
        ("school.teach", "Set tests, curriculum and tutorials; enter scores", "School"),
        ("school.approve", "Approve teachers' work", "School"),
        ("school.fees", "Manage school fees and payments", "School"),
        ("school.payroll", "Manage salaries and payroll", "School"),

        // Control plane (BackOffice*)
        ("admin.overview",              "View control-plane overview and analytics",        "ControlPlane"),
        ("admin.workspaces",            "View merchant workspaces",                         "ControlPlane"),
        ("admin.workspaces.manage",     "Suspend, lock and change workspaces; extend trials", "ControlPlane"),
        ("admin.users",                 "Manage platform users",                            "ControlPlane"),
        ("admin.product",               "Manage product registry and modules",              "ControlPlane"),
        ("admin.plans",                 "View subscription plans and trial codes",          "ControlPlane"),
        ("admin.plans.manage",          "Edit plan prices and limits; create trial codes",  "ControlPlane"),
        ("admin.support",               "Manage support inbox",                             "ControlPlane"),
        ("admin.operators",             "Invite and manage operators",                      "ControlPlane"),
        ("admin.merchants",             "Provision merchants",                              "ControlPlane"),
        ("admin.payouts",               "Reconcile inflows and send payouts",               "ControlPlane"),
        ("admin.edu",                   "Run AutVent Edu: settings, tutors, questions, courses", "ControlPlane"),
    ];

    /// <summary>Write permissions split out of a view one: (new write permission, the view permission it came from).</summary>
    private static readonly (string Manage, string View)[] SplitPermissions =
    [
        ("admin.workspaces.manage", "admin.workspaces"),
        ("admin.plans.manage", "admin.plans")
    ];

    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var created = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, description, group) in DefaultPermissions)
        {
            var exists = unitOfWork.Query<Permission>()
                .Any(x => x.Name.ToLower() == name.ToLower());

            if (!exists)
            {
                created.Add(name);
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

        await CarryOverSplitGrantsAsync(created, cancellationToken);
        await SeedOwnerRolePermissionsAsync(cancellationToken);
        await SeedBackOfficeRolePermissionsAsync(cancellationToken);
    }

    /// <summary>
    /// The first time a write permission is split out of a view one, operators who were picked
    /// that section by hand get the write permission too, so nobody loses what they could do.
    /// Runs only when the permission is created, so a later removal by a super admin sticks.
    /// </summary>
    private async Task CarryOverSplitGrantsAsync(IReadOnlySet<string> created, CancellationToken cancellationToken)
    {
        foreach (var (manage, view) in SplitPermissions)
        {
            if (!created.Contains(manage)) continue;

            var manageId = await unitOfWork.Query<Permission>()
                .Where(x => x.Name == manage)
                .Select(x => x.Id)
                .FirstAsync(cancellationToken);

            var userIds = await unitOfWork.Query<UserPermission>()
                .Where(x => x.IsActive && !x.IsDeleted && x.Permission.Name == view)
                .Select(x => x.UserId)
                .Distinct()
                .ToListAsync(cancellationToken);

            foreach (var userId in userIds)
            {
                await unitOfWork.CreateAsync(new UserPermission
                {
                    UserId = userId,
                    PermissionId = manageId,
                    IsActive = true,
                    CreatedBy = SystemActor,
                    DateCreated = DateTime.UtcNow
                }, cancellationToken);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    // Grant the Owner role all permissions by default
    private async Task SeedOwnerRolePermissionsAsync(CancellationToken cancellationToken)
    {
        var ownerRole = await unitOfWork.Query<Role>()
            .FirstOrDefaultAsync(x => x.Name == "Owner" && x.BusinessId == null, cancellationToken);

        if (ownerRole is null) return;

        var allPermissions = await unitOfWork.Query<Permission>()
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        await EnsureRolePermissionsAsync(ownerRole.Id, allPermissions, cancellationToken);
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
                .FirstOrDefaultAsync(x => x.Name == roleName && x.BusinessId == null, cancellationToken);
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
            "admin.workspaces.manage",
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
