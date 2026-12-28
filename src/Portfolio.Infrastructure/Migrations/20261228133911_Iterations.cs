using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Portfolio.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Iterations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "after_development",
                table: "status_mapping",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "project_iteration",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    project_id = table.Column<long>(type: "bigint", nullable: false),
                    github_id = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    days = table.Column<int>(type: "integer", nullable: false),
                    missing_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_iteration", x => x.id);
                    table.ForeignKey(
                        name: "fk_project_iteration_project_project_id",
                        column: x => x.project_id,
                        principalTable: "project",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "planned_item",
                columns: table => new
                {
                    iteration_id = table.Column<long>(type: "bigint", nullable: false),
                    project_item_id = table.Column<long>(type: "bigint", nullable: false),
                    first_seen = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    removed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_planned_item", x => new { x.iteration_id, x.project_item_id });
                    table.ForeignKey(
                        name: "fk_planned_item_project_items_project_item_id",
                        column: x => x.project_item_id,
                        principalTable: "project_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_planned_item_project_iteration_iteration_id",
                        column: x => x.iteration_id,
                        principalTable: "project_iteration",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_planned_item_project_item_id",
                table: "planned_item",
                column: "project_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_project_iteration_project_id_github_id",
                table: "project_iteration",
                columns: new[] { "project_id", "github_id" },
                unique: true);

            // Unchanged boards are normally skipped. Reading each once more fetches the iteration of every card.
            migrationBuilder.Sql("UPDATE project SET items_read_for = NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "planned_item");

            migrationBuilder.DropTable(
                name: "project_iteration");

            migrationBuilder.DropColumn(
                name: "after_development",
                table: "status_mapping");
        }
    }
}
