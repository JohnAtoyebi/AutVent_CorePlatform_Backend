using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrgRemainingStatusesAsEnums : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // OrgUnits.Status → OrgRecordStatus
            migrationBuilder.AddColumn<int>(
                name: "StatusInt",
                table: "OrgUnits",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("""
                UPDATE "OrgUnits"
                SET "StatusInt" = CASE
                    WHEN lower("Status") LIKE '%pending%' THEN 2
                    WHEN lower("Status") LIKE '%cancel%' THEN 3
                    ELSE 1
                END;
                """);

            migrationBuilder.DropColumn(name: "Status", table: "OrgUnits");
            migrationBuilder.RenameColumn(name: "StatusInt", table: "OrgUnits", newName: "Status");

            // OrgPeople.Status → OrgRecordStatus
            migrationBuilder.AddColumn<int>(
                name: "StatusInt",
                table: "OrgPeople",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("""
                UPDATE "OrgPeople"
                SET "StatusInt" = CASE
                    WHEN lower("Status") LIKE '%pending%' THEN 2
                    WHEN lower("Status") LIKE '%cancel%' THEN 3
                    ELSE 1
                END;
                """);

            migrationBuilder.DropColumn(name: "Status", table: "OrgPeople");
            migrationBuilder.RenameColumn(name: "StatusInt", table: "OrgPeople", newName: "Status");

            // OrgPeople.MembershipStatus → OrgMembershipStatus?
            migrationBuilder.AddColumn<int>(
                name: "MembershipStatusInt",
                table: "OrgPeople",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "OrgPeople"
                SET "MembershipStatusInt" = CASE
                    WHEN "MembershipStatus" IS NULL OR btrim("MembershipStatus") = '' THEN NULL
                    WHEN lower("MembershipStatus") LIKE '%lapse%' THEN 2
                    WHEN lower("MembershipStatus") LIKE '%pending%' THEN 3
                    ELSE 1
                END;
                """);

            migrationBuilder.DropColumn(name: "MembershipStatus", table: "OrgPeople");
            migrationBuilder.RenameColumn(name: "MembershipStatusInt", table: "OrgPeople", newName: "MembershipStatus");

            // OrgAnnouncements.Status → OrgAnnouncementStatus
            migrationBuilder.AddColumn<int>(
                name: "StatusInt",
                table: "OrgAnnouncements",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.Sql("""
                UPDATE "OrgAnnouncements"
                SET "StatusInt" = CASE
                    WHEN lower("Status") LIKE '%pending%' THEN 2
                    WHEN lower("Status") LIKE '%cancel%' THEN 3
                    ELSE 1
                END;
                """);

            migrationBuilder.DropColumn(name: "Status", table: "OrgAnnouncements");
            migrationBuilder.RenameColumn(name: "StatusInt", table: "OrgAnnouncements", newName: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "StatusText",
                table: "OrgUnits",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Active");

            migrationBuilder.Sql("""
                UPDATE "OrgUnits"
                SET "StatusText" = CASE "Status"
                    WHEN 2 THEN 'Pending'
                    WHEN 3 THEN 'Cancelled'
                    ELSE 'Active'
                END;
                """);

            migrationBuilder.DropColumn(name: "Status", table: "OrgUnits");
            migrationBuilder.RenameColumn(name: "StatusText", table: "OrgUnits", newName: "Status");

            migrationBuilder.AddColumn<string>(
                name: "StatusText",
                table: "OrgPeople",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Active");

            migrationBuilder.Sql("""
                UPDATE "OrgPeople"
                SET "StatusText" = CASE "Status"
                    WHEN 2 THEN 'Pending'
                    WHEN 3 THEN 'Cancelled'
                    ELSE 'Active'
                END;
                """);

            migrationBuilder.DropColumn(name: "Status", table: "OrgPeople");
            migrationBuilder.RenameColumn(name: "StatusText", table: "OrgPeople", newName: "Status");

            migrationBuilder.AddColumn<string>(
                name: "MembershipStatusText",
                table: "OrgPeople",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "OrgPeople"
                SET "MembershipStatusText" = CASE "MembershipStatus"
                    WHEN 2 THEN 'Lapsed'
                    WHEN 3 THEN 'Pending'
                    WHEN 1 THEN 'Active'
                    ELSE NULL
                END;
                """);

            migrationBuilder.DropColumn(name: "MembershipStatus", table: "OrgPeople");
            migrationBuilder.RenameColumn(name: "MembershipStatusText", table: "OrgPeople", newName: "MembershipStatus");

            migrationBuilder.AddColumn<string>(
                name: "StatusText",
                table: "OrgAnnouncements",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Published");

            migrationBuilder.Sql("""
                UPDATE "OrgAnnouncements"
                SET "StatusText" = CASE "Status"
                    WHEN 2 THEN 'Pending'
                    WHEN 3 THEN 'Cancelled'
                    ELSE 'Published'
                END;
                """);

            migrationBuilder.DropColumn(name: "Status", table: "OrgAnnouncements");
            migrationBuilder.RenameColumn(name: "StatusText", table: "OrgAnnouncements", newName: "Status");
        }
    }
}
