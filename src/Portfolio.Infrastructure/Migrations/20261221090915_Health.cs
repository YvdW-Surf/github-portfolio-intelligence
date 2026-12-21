using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Portfolio.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Health : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "role_set_at",
                table: "repository",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "role_set_by",
                table: "repository",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "health_rule",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    organisation_id = table.Column<long>(type: "bigint", nullable: true),
                    role = table.Column<string>(type: "text", nullable: false),
                    indicator = table.Column<string>(type: "text", nullable: false),
                    weight = table.Column<int>(type: "integer", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    changed_by = table.Column<long>(type: "bigint", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_health_rule", x => x.id);
                    table.CheckConstraint("ck_health_rule_weight", "weight BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "fk_health_rule_app_user_changed_by",
                        column: x => x.changed_by,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_health_rule_organisation_organisation_id",
                        column: x => x.organisation_id,
                        principalTable: "organisation",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "ix_repository_role_set_by",
                table: "repository",
                column: "role_set_by");

            migrationBuilder.CreateIndex(
                name: "ix_health_rule_changed_by",
                table: "health_rule",
                column: "changed_by");

            migrationBuilder.CreateIndex(
                name: "ix_health_rule_organisation_id_role_indicator",
                table: "health_rule",
                columns: new[] { "organisation_id", "role", "indicator" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.AddForeignKey(
                name: "fk_repository_app_user_role_set_by",
                table: "repository",
                column: "role_set_by",
                principalTable: "app_user",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_repository_app_user_role_set_by",
                table: "repository");

            migrationBuilder.DropTable(
                name: "health_rule");

            migrationBuilder.DropIndex(
                name: "ix_repository_role_set_by",
                table: "repository");

            migrationBuilder.DropColumn(
                name: "role_set_at",
                table: "repository");

            migrationBuilder.DropColumn(
                name: "role_set_by",
                table: "repository");
        }
    }
}
