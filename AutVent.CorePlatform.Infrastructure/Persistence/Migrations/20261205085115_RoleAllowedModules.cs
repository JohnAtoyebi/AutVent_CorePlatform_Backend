using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RoleAllowedModules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AllowedModulesJson",
                table: "Roles",
                type: "text",
                nullable: true);

            // People who joined with a link had the whole workspace open. Their Member role now
            // opens no modules until the owner picks some. Other existing roles keep every module.
            migrationBuilder.Sql(
                "UPDATE \"Roles\" SET \"AllowedModulesJson\" = '[]' " +
                "WHERE \"Name\" = 'Member' AND \"BusinessId\" IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AllowedModulesJson",
                table: "Roles");
        }
    }
}
