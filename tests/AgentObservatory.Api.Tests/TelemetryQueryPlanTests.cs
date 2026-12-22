using System.Text.Json;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace AgentObservatory.Api.Tests;

public sealed class TelemetryQueryPlanTests
{
    [Fact]
    [Trait("Category", "Database")]
    public async Task HistoryQueriesUseOrderedRunAndFilterIndexesOnSelectiveData()
    {
        await using var database = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await database.StartAsync();
        await ProjectRunDatabase.ApplyAsync(database.GetConnectionString(),
            "001_telemetry_events.sql", "002_projects_runs.sql", "003_telemetry_run_fk.sql",
            "004_telemetry_filter_indexes.sql");

        await using var connection = new NpgsqlConnection(database.GetConnectionString());
        await connection.OpenAsync();
        // Two runs in one project; rare types/statuses and many equal-order prefixes.
        await using (var seed = new NpgsqlCommand("""
            INSERT INTO projects (id, name, created_at)
            VALUES ('00000000-0000-0000-0000-000000000001', 'Query plan', now());
            INSERT INTO runs (project_id, id, status, started_at)
            VALUES ('00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000002', 'Running', now()),
                   ('00000000-0000-0000-0000-000000000001', '00000000-0000-0000-0000-000000000003', 'Running', now());
            INSERT INTO telemetry_events (project_id, run_id, event_id, occurred_at, payload)
            SELECT '00000000-0000-0000-0000-000000000001'::uuid,
                   CASE WHEN i <= 30000 THEN '00000000-0000-0000-0000-000000000002'::uuid
                        ELSE '00000000-0000-0000-0000-000000000003'::uuid END,
                   md5(i::text)::uuid, timestamptz '2026-01-01 00:00:00+00' + i * interval '1 second',
                   jsonb_build_object('type', CASE WHEN i % 100 = 0 THEN 'retry'
                          WHEN i % 101 = 0 THEN 'error' ELSE 'toolCallStarted' END,
                       'status', CASE WHEN i % 100 <> 0 AND i % 101 = 0 THEN 'failed' ELSE 'running' END,
                       'name', 'Query plan fixture')
            FROM generate_series(1, 40000) i;
            ANALYZE telemetry_events;
            """, connection))
            await seed.ExecuteNonQueryAsync();

        const string prefix = """
            EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)
            SELECT payload, occurred_at, event_id FROM telemetry_events
            WHERE project_id = @project AND run_id = @run
            """;
        const string suffix = " ORDER BY occurred_at, event_id LIMIT 20";
        async Task Explain(string predicate, string expectedIndex, Action<NpgsqlCommand> configure)
        {
            await using var command = new NpgsqlCommand(prefix + " AND " + predicate + suffix, connection);
            command.Parameters.AddWithValue("project", Guid.Parse("00000000-0000-0000-0000-000000000001"));
            command.Parameters.AddWithValue("run", Guid.Parse("00000000-0000-0000-0000-000000000002"));
            configure(command);
            using var document = JsonDocument.Parse((string)(await command.ExecuteScalarAsync())!);
            var plan = document.RootElement[0].GetProperty("Plan");
            Assert.Equal(20, plan.GetProperty("Actual Rows").GetInt32());
            Assert.Contains(expectedIndex, Indexes(plan));
        }
        await Explain("(occurred_at, event_id) > (@time, @id)", "ix_telemetry_events_run", command =>
        {
            command.Parameters.AddWithValue("time", new DateTimeOffset(2026, 1, 1, 7, 0, 0, TimeSpan.Zero));
            command.Parameters.AddWithValue("id", Guid.Empty);
        });
        await Explain("payload->>'type' = @type", "ix_telemetry_events_run_type",
            command => command.Parameters.AddWithValue("type", "retry"));
        await Explain("payload->>'status' = @status", "ix_telemetry_events_run_status",
            command => command.Parameters.AddWithValue("status", "failed"));
    }

    private static IEnumerable<string> Indexes(JsonElement plan)
    {
        if (plan.TryGetProperty("Index Name", out var name)) yield return name.GetString()!;
        if (plan.TryGetProperty("Plans", out var children))
            foreach (var child in children.EnumerateArray())
                foreach (var index in Indexes(child)) yield return index;
    }
}
