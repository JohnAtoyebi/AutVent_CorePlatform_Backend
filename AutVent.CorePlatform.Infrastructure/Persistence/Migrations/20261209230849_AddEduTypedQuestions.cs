using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEduTypedQuestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TypedJson",
                table: "EduSessions",
                type: "text",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "AcceptedJson",
                table: "EduQuestions",
                type: "text",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "EduQuestions",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Choice");

            migrationBuilder.AddColumn<bool>(
                name: "MatchCase",
                table: "EduQuestions",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TypedJson",
                table: "EduSessions");

            migrationBuilder.DropColumn(
                name: "AcceptedJson",
                table: "EduQuestions");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "EduQuestions");

            migrationBuilder.DropColumn(
                name: "MatchCase",
                table: "EduQuestions");
        }
    }
}
