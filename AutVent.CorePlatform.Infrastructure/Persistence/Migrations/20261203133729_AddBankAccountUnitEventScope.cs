using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBankAccountUnitEventScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BusinessBankAccounts_BusinessId",
                table: "BusinessBankAccounts");

            migrationBuilder.AddColumn<long>(
                name: "EventId",
                table: "BusinessBankAccounts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UnitId",
                table: "BusinessBankAccounts",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_BusinessBankAccounts_BusinessId_EventId",
                table: "BusinessBankAccounts",
                columns: new[] { "BusinessId", "EventId" });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessBankAccounts_BusinessId_UnitId",
                table: "BusinessBankAccounts",
                columns: new[] { "BusinessId", "UnitId" });

            migrationBuilder.CreateIndex(
                name: "IX_BusinessBankAccounts_EventId",
                table: "BusinessBankAccounts",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessBankAccounts_UnitId",
                table: "BusinessBankAccounts",
                column: "UnitId");

            migrationBuilder.AddForeignKey(
                name: "FK_BusinessBankAccounts_OrgEvents_EventId",
                table: "BusinessBankAccounts",
                column: "EventId",
                principalTable: "OrgEvents",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_BusinessBankAccounts_OrgUnits_UnitId",
                table: "BusinessBankAccounts",
                column: "UnitId",
                principalTable: "OrgUnits",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BusinessBankAccounts_OrgEvents_EventId",
                table: "BusinessBankAccounts");

            migrationBuilder.DropForeignKey(
                name: "FK_BusinessBankAccounts_OrgUnits_UnitId",
                table: "BusinessBankAccounts");

            migrationBuilder.DropIndex(
                name: "IX_BusinessBankAccounts_BusinessId_EventId",
                table: "BusinessBankAccounts");

            migrationBuilder.DropIndex(
                name: "IX_BusinessBankAccounts_BusinessId_UnitId",
                table: "BusinessBankAccounts");

            migrationBuilder.DropIndex(
                name: "IX_BusinessBankAccounts_EventId",
                table: "BusinessBankAccounts");

            migrationBuilder.DropIndex(
                name: "IX_BusinessBankAccounts_UnitId",
                table: "BusinessBankAccounts");

            migrationBuilder.DropColumn(
                name: "EventId",
                table: "BusinessBankAccounts");

            migrationBuilder.DropColumn(
                name: "UnitId",
                table: "BusinessBankAccounts");

            migrationBuilder.CreateIndex(
                name: "IX_BusinessBankAccounts_BusinessId",
                table: "BusinessBankAccounts",
                column: "BusinessId");
        }
    }
}
