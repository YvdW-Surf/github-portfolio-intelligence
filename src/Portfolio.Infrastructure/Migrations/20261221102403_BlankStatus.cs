using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Portfolio.Infrastructure.Migrations
{
    /// <summary>
    /// GitHub reports a card without a status as an empty name. Those were stored as a status called "", which cannot be
    /// mapped and left every item that ever had it out of the flow figures. Store them as no status instead.
    /// The history builder skips periods without a status, so removing them gives the same result as rebuilding.
    /// </summary>
    public partial class BlankStatus : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE event_record SET previous_status = NULL WHERE btrim(previous_status) = '';
                UPDATE event_record SET status = NULL WHERE btrim(status) = '';
                DELETE FROM status_period WHERE btrim(status) = '';
                UPDATE project_item SET current_status = NULL WHERE btrim(current_status) = '';
                UPDATE project_item SET initial_status = NULL WHERE btrim(initial_status) = '';
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: an empty name and no status mean the same.
        }
    }
}
