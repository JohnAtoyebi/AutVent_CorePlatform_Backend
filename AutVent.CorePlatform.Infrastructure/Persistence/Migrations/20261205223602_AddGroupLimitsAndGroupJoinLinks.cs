using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGroupLimitsAndGroupJoinLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "UnitId",
                table: "WorkspaceInviteLinks",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxMembers",
                table: "OrgUnits",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceInviteLinks_UnitId",
                table: "WorkspaceInviteLinks",
                column: "UnitId");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkspaceInviteLinks_OrgUnits_UnitId",
                table: "WorkspaceInviteLinks",
                column: "UnitId",
                principalTable: "OrgUnits",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkspaceInviteLinks_OrgUnits_UnitId",
                table: "WorkspaceInviteLinks");

            migrationBuilder.DropIndex(
                name: "IX_WorkspaceInviteLinks_UnitId",
                table: "WorkspaceInviteLinks");

            migrationBuilder.DropColumn(
                name: "UnitId",
                table: "WorkspaceInviteLinks");

            migrationBuilder.DropColumn(
                name: "MaxMembers",
                table: "OrgUnits");
        }
    }
}
