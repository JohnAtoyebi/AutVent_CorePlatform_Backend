using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEduCountry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Country",
                table: "EduTutors",
                type: "character varying(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "NG");

            migrationBuilder.AddColumn<string>(
                name: "Country",
                table: "EduProfiles",
                type: "character varying(2)",
                maxLength: 2,
                nullable: false,
                defaultValue: "NG");

            migrationBuilder.CreateIndex(
                name: "IX_EduTutors_Country",
                table: "EduTutors",
                column: "Country");

            migrationBuilder.CreateIndex(
                name: "IX_EduProfiles_Country",
                table: "EduProfiles",
                column: "Country");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EduTutors_Country",
                table: "EduTutors");

            migrationBuilder.DropIndex(
                name: "IX_EduProfiles_Country",
                table: "EduProfiles");

            migrationBuilder.DropColumn(
                name: "Country",
                table: "EduTutors");

            migrationBuilder.DropColumn(
                name: "Country",
                table: "EduProfiles");
        }
    }
}
