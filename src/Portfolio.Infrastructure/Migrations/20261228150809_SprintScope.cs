using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Portfolio.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SprintScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_planned_item",
                table: "planned_item");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "scope_fixed_at",
                table: "project_iteration",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "id",
                table: "planned_item",
                type: "bigint",
                nullable: false,
                defaultValue: 0L)
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

            migrationBuilder.AddPrimaryKey(
                name: "pk_planned_item",
                table: "planned_item",
                column: "id");

            migrationBuilder.CreateIndex(
                name: "ix_planned_item_iteration_id_project_item_id",
                table: "planned_item",
                columns: new[] { "iteration_id", "project_item_id" },
                unique: true,
                filter: "removed_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "pk_planned_item",
                table: "planned_item");

            migrationBuilder.DropIndex(
                name: "ix_planned_item_iteration_id_project_item_id",
                table: "planned_item");

            migrationBuilder.DropColumn(
                name: "scope_fixed_at",
                table: "project_iteration");

            migrationBuilder.DropColumn(
                name: "id",
                table: "planned_item");

            migrationBuilder.AddPrimaryKey(
                name: "pk_planned_item",
                table: "planned_item",
                columns: new[] { "iteration_id", "project_item_id" });
        }
    }
}
