using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Portfolio.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MissingLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "checklist",
                table: "work_item",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'"); // For the issues that are there already.

            migrationBuilder.AddColumn<List<string>>(
                name: "mentioned_in",
                table: "work_item",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'"); // For the issues that are there already.

            migrationBuilder.CreateTable(
                name: "dismissed_link",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    first_id = table.Column<long>(type: "bigint", nullable: false),
                    second_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dismissed_link", x => x.id);
                    table.ForeignKey(
                        name: "fk_dismissed_link_work_items_first_id",
                        column: x => x.first_id,
                        principalTable: "work_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_dismissed_link_work_items_second_id",
                        column: x => x.second_id,
                        principalTable: "work_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_dismissed_link_first_id_second_id",
                table: "dismissed_link",
                columns: new[] { "first_id", "second_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_dismissed_link_second_id",
                table: "dismissed_link",
                column: "second_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dismissed_link");

            migrationBuilder.DropColumn(
                name: "checklist",
                table: "work_item");

            migrationBuilder.DropColumn(
                name: "mentioned_in",
                table: "work_item");
        }
    }
}
