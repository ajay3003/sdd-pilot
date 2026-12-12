using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirkNext.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class UserStoryStatusRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_story_status_records",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SnapshotKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ApplicationKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    StoryKey = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    StoryId = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    SpecificationPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Completed = table.Column<int>(type: "integer", nullable: false),
                    Eligible = table.Column<int>(type: "integer", nullable: false),
                    RuleVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ImportedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_story_status_records", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_user_story_status_records_ApplicationKey",
                table: "user_story_status_records",
                column: "ApplicationKey");

            migrationBuilder.CreateIndex(
                name: "IX_user_story_status_records_ProjectKey_SnapshotKey_StoryKey",
                table: "user_story_status_records",
                columns: new[] { "ProjectKey", "SnapshotKey", "StoryKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_story_status_records");
        }
    }
}
