using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEduEmailSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EmailChildResults",
                table: "EduProfiles",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "EmailResults",
                table: "EduProfiles",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "EmailToken",
                table: "EduProfiles",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EmailWeeklySummary",
                table: "EduProfiles",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "WeeklySummarySentAtUtc",
                table: "EduProfiles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EduProfiles_EmailToken",
                table: "EduProfiles",
                column: "EmailToken",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EduProfiles_EmailToken",
                table: "EduProfiles");

            migrationBuilder.DropColumn(
                name: "EmailChildResults",
                table: "EduProfiles");

            migrationBuilder.DropColumn(
                name: "EmailResults",
                table: "EduProfiles");

            migrationBuilder.DropColumn(
                name: "EmailToken",
                table: "EduProfiles");

            migrationBuilder.DropColumn(
                name: "EmailWeeklySummary",
                table: "EduProfiles");

            migrationBuilder.DropColumn(
                name: "WeeklySummarySentAtUtc",
                table: "EduProfiles");
        }
    }
}
