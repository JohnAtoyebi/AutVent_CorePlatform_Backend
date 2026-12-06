using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentPeriodToBillingTransactions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PeriodEnd",
                table: "BillingSubscriptionTransactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PeriodStart",
                table: "BillingSubscriptionTransactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlanChange",
                table: "BillingSubscriptionTransactions",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            // Best effort for payments made before this was recorded: the subscription the payment
            // created has the same workspace and plan and was written in the same save.
            migrationBuilder.Sql("""
                WITH matched AS (
                    SELECT DISTINCT ON (t."Id")
                        t."Id", bs."PlanStartDate", bs."PlanEndDate"
                    FROM "BillingSubscriptionTransactions" t
                    JOIN "BusinessSubscriptions" bs
                      ON bs."BusinessId" = t."BusinessId"
                     AND bs."SubscriptionPlanId" = t."SubscriptionPlanId"
                     AND bs."PlanStartDate" IS NOT NULL
                     AND bs."DateCreated" BETWEEN t."VerifiedAt" - INTERVAL '2 minutes' AND t."VerifiedAt" + INTERVAL '2 minutes'
                    WHERE t."VerificationStatus" = 'Verified'
                      AND t."VerifiedAt" IS NOT NULL
                      AND t."PeriodStart" IS NULL
                    ORDER BY t."Id", ABS(EXTRACT(EPOCH FROM bs."DateCreated" - t."VerifiedAt"))
                )
                UPDATE "BillingSubscriptionTransactions" t
                SET "PeriodStart" = matched."PlanStartDate",
                    "PeriodEnd" = matched."PlanEndDate"
                FROM matched
                WHERE t."Id" = matched."Id";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PeriodEnd",
                table: "BillingSubscriptionTransactions");

            migrationBuilder.DropColumn(
                name: "PeriodStart",
                table: "BillingSubscriptionTransactions");

            migrationBuilder.DropColumn(
                name: "PlanChange",
                table: "BillingSubscriptionTransactions");
        }
    }
}
