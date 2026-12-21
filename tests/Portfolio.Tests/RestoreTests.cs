using Portfolio.Application;
using Portfolio.Domain;

namespace Portfolio.Tests;

/// <summary>
/// The backup and restore procedure of docs/DOCKER.md: a custom-format pg_dump, restored over a changed database with
/// pg_restore --clean --if-exists --single-transaction. Afterwards every table and the answers of the application match the backup.
/// </summary>
public sealed class RestoreTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    // The number of rows in every table, in one line, so that two moments can be compared.
    private const string RowCounts = """
        SELECT string_agg(table_name || '=' || (xpath('/row/c/text()', query_to_xml(format('SELECT count(*) AS c FROM %I', table_name), false, true, '')))[1]::text, ' ' ORDER BY table_name)
        FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'
        """;

    [Fact]
    public async Task A_backup_restores_every_table_and_the_application_reads_it()
    {
        await ConnectAsync();
        await SyncAsync();
        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, [new("To do", StatusCategory.ToDo, null), new("Done", StatusCategory.Done, null)]))).EnsureSuccessStatusCode();
        (await Post(admin, "/api/views", new NewView("Roadmap", "/flow", "project=1"))).EnsureSuccessStatusCode();
        var counts = await DatabaseToolAsync("psql", "-At", "-c", RowCounts);
        var flow = await Get<FlowView>(admin, "/api/flow");
        var audit = await admin.GetStringAsync("/api/admin/audit", Ct);
        var dump = $"/tmp/{Guid.NewGuid():N}.dump";
        await DatabaseToolAsync("pg_dump", "-Fc", "-f", dump);

        // Work goes on after the backup: a mapping changes, a view is added, a sync runs.
        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, [new("Done", StatusCategory.Excluded, null)]))).EnsureSuccessStatusCode();
        (await Post(admin, "/api/views", new NewView("Later", "/", ""))).EnsureSuccessStatusCode();
        await SyncAsync();
        Assert.NotEqual(counts, await DatabaseToolAsync("psql", "-At", "-c", RowCounts));

        await DatabaseToolAsync("pg_restore", "--clean", "--if-exists", "--single-transaction", dump);

        Assert.Equal(counts, await DatabaseToolAsync("psql", "-At", "-c", RowCounts));
        Assert.Contains("saved_view=1", counts);
        Assert.Equal(flow.Report.Completed, (await Get<FlowView>(admin, "/api/flow")).Report.Completed);
        Assert.Equal(audit, await admin.GetStringAsync("/api/admin/audit", Ct));
        Assert.Equal(["Roadmap"], (await Get<List<ViewView>>(admin, "/api/views")).Select(v => v.Name));
    }
}
