using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portfolio.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WorkflowsRead : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "workflows_read_at",
                table: "repository",
                type: "timestamp with time zone",
                nullable: true);

            // Workflows already stored were read before. Repositories without any stay unknown until the next run reads them.
            migrationBuilder.Sql("UPDATE repository SET workflows_read_at = now() WHERE id IN (SELECT repository_id FROM workflow)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "workflows_read_at",
                table: "repository");
        }
    }
}
