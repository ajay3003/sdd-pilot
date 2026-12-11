using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BirkNext.Api.Data.ApplicationLog.Migrations
{
    /// <inheritdoc />
    public partial class InitialApplicationLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "app_log");

            migrationBuilder.CreateTable(
                name: "log_entry",
                schema: "app_log",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    level = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    level_rank = table.Column<short>(type: "smallint", nullable: false),
                    category = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    area = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    message = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    exception = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    event_id = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_log_entry", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_log_entry_area_id",
                schema: "app_log",
                table: "log_entry",
                columns: new[] { "area", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_log_entry_time",
                schema: "app_log",
                table: "log_entry",
                column: "time");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "log_entry",
                schema: "app_log");
        }
    }
}
