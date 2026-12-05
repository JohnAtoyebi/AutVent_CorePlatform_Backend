using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlanVirtualAccountLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxVirtualAccounts",
                table: "SubscriptionPlanDefinitions",
                type: "integer",
                nullable: true);

            // Databases that already have the plans get the new limits too (the seeder only adds missing plans).
            // Enterprise stays unlimited. Workspaces already over a limit keep what they have; they just can't add more.
            migrationBuilder.Sql("""
                UPDATE "SubscriptionPlanDefinitions"
                SET "MaxVirtualAccounts" = 1, "MaxStaff" = 1, "MaxPeople" = 5
                WHERE "Plan" = 'Starter';

                UPDATE "SubscriptionPlanDefinitions"
                SET "MaxVirtualAccounts" = 5, "MaxStaff" = 5, "MaxPeople" = 100
                WHERE "Plan" = 'Growth';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxVirtualAccounts",
                table: "SubscriptionPlanDefinitions");
        }
    }
}
