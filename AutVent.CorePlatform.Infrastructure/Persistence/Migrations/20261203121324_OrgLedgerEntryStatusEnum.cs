using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrgLedgerEntryStatusEnum : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StatusInt",
                table: "OrgLedgerEntries",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("""
                UPDATE "OrgLedgerEntries"
                SET "StatusInt" = CASE
                    WHEN lower("Status") LIKE '%pending%' THEN 2
                    WHEN lower("Status") LIKE '%cancel%' THEN 3
                    ELSE 1
                END;
                """);

            migrationBuilder.DropColumn(
                name: "Status",
                table: "OrgLedgerEntries");

            migrationBuilder.RenameColumn(
                name: "StatusInt",
                table: "OrgLedgerEntries",
                newName: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StatusText",
                table: "OrgLedgerEntries",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Recorded");

            migrationBuilder.Sql("""
                UPDATE "OrgLedgerEntries"
                SET "StatusText" = CASE "Status"
                    WHEN 2 THEN 'Pending'
                    WHEN 3 THEN 'Cancelled'
                    ELSE 'Recorded'
                END;
                """);

            migrationBuilder.DropColumn(
                name: "Status",
                table: "OrgLedgerEntries");

            migrationBuilder.RenameColumn(
                name: "StatusText",
                table: "OrgLedgerEntries",
                newName: "Status");
        }
    }
}
