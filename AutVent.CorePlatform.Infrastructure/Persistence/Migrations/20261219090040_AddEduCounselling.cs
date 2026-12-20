using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AutVent.CorePlatform.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEduCounselling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "CounselRequestId",
                table: "EduMessages",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EduCounselRequests",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    UserName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Topic = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Question = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    CourseWanted = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    SchoolWanted = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AssignedToUserId = table.Column<long>(type: "bigint", nullable: true),
                    AssignedToName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ClosedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ClosedByName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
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
                    table.PrimaryKey("PK_EduCounselRequests", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EduMessages_CounselRequestId",
                table: "EduMessages",
                column: "CounselRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_EduCounselRequests_Status",
                table: "EduCounselRequests",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_EduCounselRequests_UserId",
                table: "EduCounselRequests",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_EduCounselRequests_UserId_Open",
                table: "EduCounselRequests",
                column: "UserId",
                unique: true,
                filter: "\"Status\" = 'Open' AND NOT \"IsDeleted\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EduCounselRequests");

            migrationBuilder.DropIndex(
                name: "IX_EduMessages_CounselRequestId",
                table: "EduMessages");

            migrationBuilder.DropColumn(
                name: "CounselRequestId",
                table: "EduMessages");
        }
    }
}
