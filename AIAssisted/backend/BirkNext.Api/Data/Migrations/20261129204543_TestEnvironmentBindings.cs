using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BirkNext.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TestEnvironmentBindings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "test_environment_bindings",
                columns: table => new
                {
                    EnvironmentId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    EnvironmentName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ApplicationKey = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    ImportId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SnapshotId = table.Column<Guid>(type: "uuid", nullable: false),
                    BoundAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    BoundBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_test_environment_bindings", x => x.EnvironmentId);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "test_environment_bindings");
        }
    }
}
