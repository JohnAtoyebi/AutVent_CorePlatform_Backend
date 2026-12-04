using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDateSuspended : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DateSuspended",
                table: "Businesses",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DateSuspended",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE "Businesses"
                SET "DateSuspended" = COALESCE("DateUpdated", "DateCreated")
                WHERE "IsActive" = FALSE AND "DateSuspended" IS NULL;

                UPDATE "Users"
                SET "DateSuspended" = COALESCE("DateUpdated", "DateCreated")
                WHERE "IsActive" = FALSE AND "DateSuspended" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DateSuspended",
                table: "Businesses");

            migrationBuilder.DropColumn(
                name: "DateSuspended",
                table: "Users");
        }
    }
}
