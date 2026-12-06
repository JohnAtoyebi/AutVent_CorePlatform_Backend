using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyStaffPlacement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "DepartmentId",
                table: "Staff",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "JobTitle",
                table: "Staff",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ManagerId",
                table: "Staff",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "HeadStaffId",
                table: "OrgUnits",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Staff_DepartmentId",
                table: "Staff",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Staff_ManagerId",
                table: "Staff",
                column: "ManagerId");

            migrationBuilder.CreateIndex(
                name: "IX_OrgUnits_HeadStaffId",
                table: "OrgUnits",
                column: "HeadStaffId");

            migrationBuilder.AddForeignKey(
                name: "FK_OrgUnits_Staff_HeadStaffId",
                table: "OrgUnits",
                column: "HeadStaffId",
                principalTable: "Staff",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Staff_OrgUnits_DepartmentId",
                table: "Staff",
                column: "DepartmentId",
                principalTable: "OrgUnits",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Staff_Staff_ManagerId",
                table: "Staff",
                column: "ManagerId",
                principalTable: "Staff",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrgUnits_Staff_HeadStaffId",
                table: "OrgUnits");

            migrationBuilder.DropForeignKey(
                name: "FK_Staff_OrgUnits_DepartmentId",
                table: "Staff");

            migrationBuilder.DropForeignKey(
                name: "FK_Staff_Staff_ManagerId",
                table: "Staff");

            migrationBuilder.DropIndex(
                name: "IX_Staff_DepartmentId",
                table: "Staff");

            migrationBuilder.DropIndex(
                name: "IX_Staff_ManagerId",
                table: "Staff");

            migrationBuilder.DropIndex(
                name: "IX_OrgUnits_HeadStaffId",
                table: "OrgUnits");

            migrationBuilder.DropColumn(
                name: "DepartmentId",
                table: "Staff");

            migrationBuilder.DropColumn(
                name: "JobTitle",
                table: "Staff");

            migrationBuilder.DropColumn(
                name: "ManagerId",
                table: "Staff");

            migrationBuilder.DropColumn(
                name: "HeadStaffId",
                table: "OrgUnits");
        }
    }
}
