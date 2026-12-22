using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEduCourseGuide : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EduCourseGuides",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Course = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    SubjectsJson = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Field = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    DateCreated = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DateUpdated = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DateDeleted = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EduCourseGuides", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EduCourseGuides_SortOrder",
                table: "EduCourseGuides",
                column: "SortOrder");

            // The starting list AutVent gave, in its order. The admin can change any of it; nothing shows until the guide is switched on.
            var seeded = new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc);
            var rows = new object[StarterGuide.Length, 8];
            for (var i = 0; i < StarterGuide.Length; i++)
            {
                var (course, field, subjects) = StarterGuide[i];
                object[] row = [course, JsonSerializer.Serialize(subjects), field, i, true, false, "edu-seed", seeded];
                for (var j = 0; j < row.Length; j++) rows[i, j] = row[j];
            }
            migrationBuilder.InsertData(
                table: "EduCourseGuides",
                columns: ["Course", "SubjectsJson", "Field", "SortOrder", "IsActive", "IsDeleted", "CreatedBy", "DateCreated"],
                values: rows);
        }

        private const string Sci = "Sciences", Soc = "Social sciences", Arts = "Arts", Eng = "Use of English";

        private static readonly (string Course, string Field, string[] Subjects)[] StarterGuide =
        [
            ("Engineering", Sci, [Eng, "Mathematics", "Physics", "Chemistry"]),
            ("Medicine & Surgery", Sci, [Eng, "Biology", "Physics", "Chemistry"]),
            ("Microbiology", Sci, [Eng, "Biology", "Physics", "Chemistry"]),
            ("Economics", Soc, [Eng, "Mathematics", "Economics", "Any other social science subject"]),
            ("Sociology", Soc, [Eng, "Mathematics", "Economics", "Any other social science subject"]),
            ("Psychology", Soc, [Eng, "Mathematics", "Economics", "Any other social science subject"]),
            ("Computer Science", Sci, [Eng, "Mathematics", "Physics", "Chemistry"]),
            ("Nursing", Sci, [Eng, "Biology", "Physics", "Chemistry"]),
            ("Pharmacy", Sci, [Eng, "Biology", "Physics", "Chemistry"]),
            ("Biochemistry", Sci, [Eng, "Biology", "Physics", "Chemistry"]),
            ("Industrial Chemistry", Sci, [Eng, "Mathematics", "Physics", "Chemistry"]),
            ("Accounting", Soc, [Eng, "Mathematics", "Economics", "Any other social science subject"]),
            ("Geology", Sci, [Eng, "Geography", "Physics", "Chemistry"]),
            ("Mathematics", Sci, [Eng, "Mathematics", "Physics", "Chemistry"]),
            ("Political Science", Soc, [Eng, "Mathematics", "Economics", "Any other social science subject"]),
            ("Public Administration", Soc, [Eng, "Mathematics", "Economics", "Any other social science subject"]),
            ("Business Administration", Soc, [Eng, "Mathematics", "Economics", "Any other social science subject"]),
            ("Banking and Finance", Soc, [Eng, "Mathematics", "Economics", "Any other social science subject"]),
            ("Law", Arts, [Eng, "Literature in English", "Government", "Any other social science subject"]),
            ("English and Literary Studies", Arts, [Eng, "Government", "Economics", "Any other arts subject"]),
            ("Mass Communication", Arts, [Eng, "Literature in English", "Economics", "Any other arts subject"]),
            ("Linguistics", Arts, [Eng, "Literature in English", "Economics", "Any other arts subject"]),
            ("Philosophy", Arts, [Eng, "Literature in English", "Economics", "Any other arts subject"]),
            ("Accounting", Soc, [Eng, "Mathematics", "Economics", "Government"]),
            ("Business Management", Soc, [Eng, "Economics", "Mathematics", "Any other subject"]),
            ("Estate Management", Soc, [Eng, "Mathematics", "Economics", "Any other subject"]),
            ("Human Resources Management", Soc, [Eng, "Economics", "Government", "Any other relevant subject"]),
            ("Political Science", Soc, [Eng, "Government", "History, or two other social science or arts subjects"]),
        ];

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EduCourseGuides");
        }
    }
}
