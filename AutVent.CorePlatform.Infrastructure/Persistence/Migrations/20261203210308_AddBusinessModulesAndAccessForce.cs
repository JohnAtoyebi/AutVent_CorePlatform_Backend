using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBusinessModulesAndAccessForce : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE "Businesses" ADD COLUMN IF NOT EXISTS "AccessForce" character varying(32);
                ALTER TABLE "Businesses" ADD COLUMN IF NOT EXISTS "EnabledModulesJson" text;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AccessForce",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "EnabledModulesJson",
                table: "Businesses");
        }
    }
}
