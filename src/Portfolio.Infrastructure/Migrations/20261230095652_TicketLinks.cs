using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portfolio.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TicketLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "blocked_by",
                table: "work_item",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'"); // For the issues that are there already.

            migrationBuilder.AddColumn<string>(
                name: "parent_github_id",
                table: "work_item",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "blocked_by",
                table: "work_item");

            migrationBuilder.DropColumn(
                name: "parent_github_id",
                table: "work_item");
        }
    }
}
