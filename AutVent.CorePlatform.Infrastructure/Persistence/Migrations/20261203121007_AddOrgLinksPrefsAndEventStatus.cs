using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrgLinksPrefsAndEventStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "EventId",
                table: "OrgLedgerEntries",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitId",
                table: "OrgLedgerEntries",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StatusInt",
                table: "OrgEvents",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("""
                UPDATE "OrgEvents"
                SET "StatusInt" = CASE
                    WHEN lower("Status") LIKE '%pending%' THEN 2
                    WHEN lower("Status") LIKE '%complete%' OR lower("Status") LIKE '%active%' THEN 3
                    WHEN lower("Status") LIKE '%cancel%' THEN 4
                    ELSE 1
                END;
                """);

            migrationBuilder.DropColumn(
                name: "Status",
                table: "OrgEvents");

            migrationBuilder.RenameColumn(
                name: "StatusInt",
                table: "OrgEvents",
                newName: "Status");

            migrationBuilder.CreateTable(
                name: "OrgEventAssignments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BusinessId = table.Column<long>(type: "bigint", nullable: false),
                    EventId = table.Column<long>(type: "bigint", nullable: false),
                    PersonId = table.Column<long>(type: "bigint", nullable: false),
                    Duty = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    DateCreated = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DateUpdated = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DateDeleted = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgEventAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrgEventAssignments_Businesses_BusinessId",
                        column: x => x.BusinessId,
                        principalTable: "Businesses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OrgEventAssignments_OrgEvents_EventId",
                        column: x => x.EventId,
                        principalTable: "OrgEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OrgEventAssignments_OrgPeople_PersonId",
                        column: x => x.PersonId,
                        principalTable: "OrgPeople",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UserNotificationPreferences",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    EmailEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    SmsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    InAppEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LowStockEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    WeeklySummaryEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    OrgActivityEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    DateCreated = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DateUpdated = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DateDeleted = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserNotificationPreferences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserNotificationPreferences_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrgLedgerEntries_EventId",
                table: "OrgLedgerEntries",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_OrgLedgerEntries_UnitId",
                table: "OrgLedgerEntries",
                column: "UnitId");

            migrationBuilder.CreateIndex(
                name: "IX_OrgEventAssignments_BusinessId",
                table: "OrgEventAssignments",
                column: "BusinessId");

            migrationBuilder.CreateIndex(
                name: "IX_OrgEventAssignments_EventId_PersonId",
                table: "OrgEventAssignments",
                columns: new[] { "EventId", "PersonId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrgEventAssignments_PersonId",
                table: "OrgEventAssignments",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_UserNotificationPreferences_UserId",
                table: "UserNotificationPreferences",
                column: "UserId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_OrgLedgerEntries_OrgEvents_EventId",
                table: "OrgLedgerEntries",
                column: "EventId",
                principalTable: "OrgEvents",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_OrgLedgerEntries_OrgUnits_UnitId",
                table: "OrgLedgerEntries",
                column: "UnitId",
                principalTable: "OrgUnits",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrgLedgerEntries_OrgEvents_EventId",
                table: "OrgLedgerEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_OrgLedgerEntries_OrgUnits_UnitId",
                table: "OrgLedgerEntries");

            migrationBuilder.DropTable(
                name: "OrgEventAssignments");

            migrationBuilder.DropTable(
                name: "UserNotificationPreferences");

            migrationBuilder.DropIndex(
                name: "IX_OrgLedgerEntries_EventId",
                table: "OrgLedgerEntries");

            migrationBuilder.DropIndex(
                name: "IX_OrgLedgerEntries_UnitId",
                table: "OrgLedgerEntries");

            migrationBuilder.DropColumn(
                name: "EventId",
                table: "OrgLedgerEntries");

            migrationBuilder.DropColumn(
                name: "UnitId",
                table: "OrgLedgerEntries");

            migrationBuilder.AddColumn<string>(
                name: "StatusText",
                table: "OrgEvents",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Scheduled");

            migrationBuilder.Sql("""
                UPDATE "OrgEvents"
                SET "StatusText" = CASE "Status"
                    WHEN 2 THEN 'Pending'
                    WHEN 3 THEN 'Completed'
                    WHEN 4 THEN 'Cancelled'
                    ELSE 'Scheduled'
                END;
                """);

            migrationBuilder.DropColumn(
                name: "Status",
                table: "OrgEvents");

            migrationBuilder.RenameColumn(
                name: "StatusText",
                table: "OrgEvents",
                newName: "Status");
        }
    }
}

