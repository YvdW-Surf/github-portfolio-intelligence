using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Portfolio.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class History : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_full",
                table: "sync_run",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "sync_run",
                type: "text",
                nullable: false,
                defaultValue: "Manual");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "issues_read_at",
                table: "repository",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "pull_requests_read_at",
                table: "repository",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "added_at",
                table: "project_item",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "history_read_for",
                table: "project_item",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "initial_status",
                table: "project_item",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "items_read_for",
                table: "project",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_full_sync",
                table: "organisation",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "event_record",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    source = table.Column<string>(type: "text", nullable: false),
                    external_id = table.Column<string>(type: "text", nullable: false),
                    project_id = table.Column<long>(type: "bigint", nullable: false),
                    work_item_id = table.Column<long>(type: "bigint", nullable: true),
                    project_item_id = table.Column<long>(type: "bigint", nullable: true),
                    previous_status = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    was_automated = table.Column<bool>(type: "boolean", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    observed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    observed_after = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_event_record", x => x.id);
                    table.ForeignKey(
                        name: "fk_event_record_project_item_project_item_id",
                        column: x => x.project_item_id,
                        principalTable: "project_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_event_record_project_project_id",
                        column: x => x.project_id,
                        principalTable: "project",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_event_record_work_item_work_item_id",
                        column: x => x.work_item_id,
                        principalTable: "work_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "project_snapshot",
                columns: table => new
                {
                    project_id = table.Column<long>(type: "bigint", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    items = table.Column<int>(type: "integer", nullable: false),
                    archived_items = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_project_snapshot", x => new { x.project_id, x.day, x.status });
                    table.ForeignKey(
                        name: "fk_project_snapshot_project_project_id",
                        column: x => x.project_id,
                        principalTable: "project",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "repository_snapshot",
                columns: table => new
                {
                    repository_id = table.Column<long>(type: "bigint", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    open_issues = table.Column<int>(type: "integer", nullable: false),
                    open_pull_requests = table.Column<int>(type: "integer", nullable: false),
                    ci_state = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_repository_snapshot", x => new { x.repository_id, x.day });
                    table.ForeignKey(
                        name: "fk_repository_snapshot_repository_repository_id",
                        column: x => x.repository_id,
                        principalTable: "repository",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "status_period",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    project_item_id = table.Column<long>(type: "bigint", nullable: false),
                    project_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "text", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    start_is_known = table.Column<bool>(type: "boolean", nullable: false),
                    quality = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_status_period", x => x.id);
                    table.ForeignKey(
                        name: "fk_status_period_project_item_project_item_id",
                        column: x => x.project_item_id,
                        principalTable: "project_item",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_status_period_project_project_id",
                        column: x => x.project_id,
                        principalTable: "project",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_event_record_project_id",
                table: "event_record",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_event_record_project_item_id",
                table: "event_record",
                column: "project_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_event_record_source_external_id",
                table: "event_record",
                columns: new[] { "source", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_event_record_work_item_id_occurred_at",
                table: "event_record",
                columns: new[] { "work_item_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_status_period_project_id_status",
                table: "status_period",
                columns: new[] { "project_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_status_period_project_item_id_started_at",
                table: "status_period",
                columns: new[] { "project_item_id", "started_at" });

            migrationBuilder.CreateIndex(
                name: "ix_status_period_started_at_ended_at",
                table: "status_period",
                columns: new[] { "started_at", "ended_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "event_record");

            migrationBuilder.DropTable(
                name: "project_snapshot");

            migrationBuilder.DropTable(
                name: "repository_snapshot");

            migrationBuilder.DropTable(
                name: "status_period");

            migrationBuilder.DropColumn(
                name: "is_full",
                table: "sync_run");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "sync_run");

            migrationBuilder.DropColumn(
                name: "issues_read_at",
                table: "repository");

            migrationBuilder.DropColumn(
                name: "pull_requests_read_at",
                table: "repository");

            migrationBuilder.DropColumn(
                name: "added_at",
                table: "project_item");

            migrationBuilder.DropColumn(
                name: "history_read_for",
                table: "project_item");

            migrationBuilder.DropColumn(
                name: "initial_status",
                table: "project_item");

            migrationBuilder.DropColumn(
                name: "items_read_for",
                table: "project");

            migrationBuilder.DropColumn(
                name: "last_full_sync",
                table: "organisation");
        }
    }
}
