using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEduOfflinePayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExternalReference",
                table: "EduPayments",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Method",
                table: "EduPayments",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Note",
                table: "EduPayments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EduPayments_ExternalReference",
                table: "EduPayments",
                column: "ExternalReference");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EduPayments_ExternalReference",
                table: "EduPayments");

            migrationBuilder.DropColumn(
                name: "ExternalReference",
                table: "EduPayments");

            migrationBuilder.DropColumn(
                name: "Method",
                table: "EduPayments");

            migrationBuilder.DropColumn(
                name: "Note",
                table: "EduPayments");
        }
    }
}
