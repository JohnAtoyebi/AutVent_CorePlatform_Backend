using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveStorePermissionsFromOrgRoles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Stock and till permissions belong to store businesses. Roles that
            // church, NGO, association, school and company workspaces own picked some up from the old
            // starter Staff role; take them off. The API no longer lets those workspaces grant them.
            migrationBuilder.Sql("""
                DELETE FROM "RolePermissions" rp
                USING "Roles" r, "Businesses" b, "Permissions" p
                WHERE rp."RoleId" = r."Id"
                  AND r."BusinessId" = b."Id"
                  AND b."OrganizationType" IN ('Company', 'School', 'Church', 'Ngo', 'Association')
                  AND rp."PermissionId" = p."Id"
                  AND (p."Name" LIKE 'inventory.%' OR p."Name" LIKE 'pos.%');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to put back: those workspaces have no stock or till to use them on.
        }
    }
}
