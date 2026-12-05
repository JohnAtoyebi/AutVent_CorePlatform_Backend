using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrgMemberDetailsAndAnnouncementAudience : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Address",
                table: "OrgPeople",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DateOfBirth",
                table: "OrgPeople",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Occupation",
                table: "OrgPeople",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Title",
                table: "OrgPeople",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Category",
                table: "OrgAnnouncements",
                type: "integer",
                nullable: false,
                // Existing announcements become General (1); 0 isn't a category.
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "RecipientPersonIds",
                table: "OrgAnnouncements",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RecipientUnitId",
                table: "OrgAnnouncements",
                type: "bigint",
                nullable: true);

            // NGOs now have Members and Communication pages. Switch them on for NGOs that
            // already saved a module list, so the new pages show without a trip to the admin.
            migrationBuilder.Sql("""
                UPDATE "Businesses" b
                SET "EnabledModulesJson" = (
                    SELECT json_agg(m ORDER BY m)::text
                    FROM (
                        SELECT jsonb_array_elements_text(b."EnabledModulesJson"::jsonb) AS m
                        UNION SELECT 'members'
                        UNION SELECT 'communication'
                    ) modules
                )
                WHERE b."OrganizationType" = 'Ngo'
                  AND b."EnabledModulesJson" IS NOT NULL
                  AND left(trim(b."EnabledModulesJson"), 1) = '[';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Address",
                table: "OrgPeople");

            migrationBuilder.DropColumn(
                name: "DateOfBirth",
                table: "OrgPeople");

            migrationBuilder.DropColumn(
                name: "Occupation",
                table: "OrgPeople");

            migrationBuilder.DropColumn(
                name: "Title",
                table: "OrgPeople");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "OrgAnnouncements");

            migrationBuilder.DropColumn(
                name: "RecipientPersonIds",
                table: "OrgAnnouncements");

            migrationBuilder.DropColumn(
                name: "RecipientUnitId",
                table: "OrgAnnouncements");
        }
    }
}
