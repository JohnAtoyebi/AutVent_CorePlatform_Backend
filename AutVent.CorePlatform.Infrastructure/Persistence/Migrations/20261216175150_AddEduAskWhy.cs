using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEduAskWhy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "SessionId",
                table: "EduQuestionReports",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SessionIndex",
                table: "EduQuestionReports",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EduQuestionReports_UserId_QuestionId",
                table: "EduQuestionReports",
                columns: new[] { "UserId", "QuestionId" },
                unique: true,
                filter: "\"Reason\" = 'AskWhy' AND \"ResolvedAtUtc\" IS NULL AND NOT \"IsDeleted\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EduQuestionReports_UserId_QuestionId",
                table: "EduQuestionReports");

            migrationBuilder.DropColumn(
                name: "SessionId",
                table: "EduQuestionReports");

            migrationBuilder.DropColumn(
                name: "SessionIndex",
                table: "EduQuestionReports");
        }
    }
}
