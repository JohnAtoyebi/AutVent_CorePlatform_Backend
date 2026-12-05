using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDonationLinkEntryType : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "EntryType",
                table: "OrgDonationLinks",
                type: "integer",
                nullable: false,
                defaultValue: 2); // OrgLedgerEntryType.Donation: every existing link is a donation link
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EntryType",
                table: "OrgDonationLinks");
        }
    }
}
