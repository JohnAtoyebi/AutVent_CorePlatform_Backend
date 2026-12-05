using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class JoinLinkRole : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "RoleId",
                table: "WorkspaceInviteLinks",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkspaceInviteLinks_RoleId",
                table: "WorkspaceInviteLinks",
                column: "RoleId");

            migrationBuilder.AddForeignKey(
                name: "FK_WorkspaceInviteLinks_Roles_RoleId",
                table: "WorkspaceInviteLinks",
                column: "RoleId",
                principalTable: "Roles",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_WorkspaceInviteLinks_Roles_RoleId",
                table: "WorkspaceInviteLinks");

            migrationBuilder.DropIndex(
                name: "IX_WorkspaceInviteLinks_RoleId",
                table: "WorkspaceInviteLinks");

            migrationBuilder.DropColumn(
                name: "RoleId",
                table: "WorkspaceInviteLinks");
        }
    }
}
