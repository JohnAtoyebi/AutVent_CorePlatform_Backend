using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPlanRecurringDuesLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxRecurringDues",
                table: "SubscriptionPlanDefinitions",
                type: "integer",
                nullable: true);

            // Databases that already have the plans get the limit too (the seeder only adds missing plans).
            // Enterprise stays unlimited.
            migrationBuilder.Sql("""
                UPDATE "SubscriptionPlanDefinitions" SET "MaxRecurringDues" = 1 WHERE "Plan" = 'Starter';
                UPDATE "SubscriptionPlanDefinitions" SET "MaxRecurringDues" = 3 WHERE "Plan" = 'Growth';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxRecurringDues",
                table: "SubscriptionPlanDefinitions");
        }
    }
}
