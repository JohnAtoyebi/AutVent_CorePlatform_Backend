using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkspaceWithdrawalRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DateDecided",
                table: "OrgPayouts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "DecidedByUserId",
                table: "OrgPayouts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Fee",
                table: "OrgPayouts",
                type: "numeric(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "RequestedByWorkspace",
                table: "OrgPayouts",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DateDecided",
                table: "OrgPayouts");

            migrationBuilder.DropColumn(
                name: "DecidedByUserId",
                table: "OrgPayouts");

            migrationBuilder.DropColumn(
                name: "Fee",
                table: "OrgPayouts");

            migrationBuilder.DropColumn(
                name: "RequestedByWorkspace",
                table: "OrgPayouts");
        }
    }
}
