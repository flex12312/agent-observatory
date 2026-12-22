using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AgentObservatory.Contracts;
using Testcontainers.PostgreSql;
using Xunit;

namespace AgentObservatory.Api.Tests;

public sealed class TelemetryHistoryTests
{
    [Fact]
    [Trait("Category", "Database")]
    public async Task KeysetPaginationAndFiltersRemainScopedAndDeterministic()
    {
        await using var database = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await database.StartAsync();
        await ProjectRunDatabase.ApplyAsync(database.GetConnectionString(),
            "001_telemetry_events.sql", "002_projects_runs.sql", "003_telemetry_run_fk.sql");
        using var factory = new BackendFactory(database.GetConnectionString());
        using var http = factory.CreateClient();
        var project = Guid.NewGuid();
        var otherProject = Guid.NewGuid();
        var run = Guid.NewGuid();
        var otherRun = Guid.NewGuid();
        foreach (var id in new[] { project, otherProject })
        {
            using var created = await http.PostAsJsonAsync("/api/projects", new { id, name = "History" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
        foreach (var pair in new[] { (project, run), (project, otherRun), (otherProject, run) })
        {
            using var created = await http.PostAsJsonAsync($"/api/projects/{pair.Item1}/runs", new { id = pair.Item2 });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        var time = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        Guid Id(int n) => Guid.Parse($"00000000-0000-0000-0000-{n:000000000000}");
        TelemetryEvent Item(int n, DateTimeOffset at, string name, bool error = true) => new()
        {
            EventId = Id(n), RunId = run, OperationId = Guid.NewGuid(), Timestamp = at,
            Type = error ? TelemetryEventType.Error : TelemetryEventType.ToolCallStarted,
            Status = error ? TelemetryStatus.Failed : TelemetryStatus.Running,
            ParentId = run, AgentId = Guid.NewGuid(), Name = name,
        };

        // Include sub-microsecond source times: PostgreSQL stores the same occurred_at.
        TelemetryEvent[] events =
        [
            Item(1, time.AddTicks(1), "Alpha%"),
            Item(2, time.AddTicks(2), "Alpha"),
            Item(3, time.AddTicks(3), "alpha%", false),
            Item(4, time.AddSeconds(1), "Beta"),
            Item(5, time.AddSeconds(2), "Alpha%"),
            Item(6, time.AddSeconds(3), "Gamma", false)
        ];
        async Task Ingest(Guid owner, params TelemetryEvent[] items)
        {
            using var response = await http.PostAsJsonAsync("/api/telemetry/events", new TelemetryBatch
            {
                SchemaVersion = 1, ProjectId = owner, Events = items
            });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        await Ingest(project, events.Reverse().ToArray());
        await Ingest(project, Item(7, time, "Alpha%") with { RunId = otherRun });
        await Ingest(otherProject, Item(8, time, "Alpha%"));

        var url = $"/api/telemetry/projects/{project}/runs/{run}/events";
        async Task<JsonElement> Get(string query = "")
        {
            using var response = await http.GetAsync(url + query);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        static Guid[] Ids(JsonElement page) => page.GetProperty("events").EnumerateArray()
            .Select(e => e.GetProperty("eventId").GetGuid()).ToArray();

        var page = await Get("?limit=2");
        Assert.Equal(new[] { Id(1), Id(2) }, Ids(page));
        Assert.True(page.GetProperty("hasMore").GetBoolean());
        var next = Uri.EscapeDataString(page.GetProperty("nextCursor").GetString()!);
        // Insert a new record before the cursor: it must not shift the next page.
        await Ingest(project, Item(9, time.AddSeconds(-1), "Late"));
        var second = await Get("?limit=2&cursor=" + next);
        Assert.Equal(new[] { Id(3), Id(4) }, Ids(second));
        var last = await Get("?limit=2&cursor=" + Uri.EscapeDataString(second.GetProperty("nextCursor").GetString()!));
        Assert.Equal(new[] { Id(5), Id(6) }, Ids(last));
        Assert.False(last.GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, last.GetProperty("nextCursor").ValueKind);

        Assert.Equal(new[] { Id(1), Id(5) }, Ids(await Get("?type=error&status=failed&q=ALPHA%25")));
        Assert.Equal(new[] { Id(3) }, Ids(await Get("?type=toolCallStarted&q=alpha")));
        Assert.Equal(new[] { Id(4) }, Ids(await Get("?from=2026-01-01T12:00:01Z&to=2026-01-01T12:00:02Z")));
        Assert.Empty(Ids(await Get("?q=%27%20OR%201%3D1")));
        Assert.Equal(new[] { Id(9), Id(1), Id(2), Id(3), Id(4), Id(5), Id(6) }, Ids(await Get()));

        foreach (var invalid in new[] { "?limit=0", "?limit=101", "?type=wrong", "?status=0",
            "?cursor=bad", "?from=2026-01-01", "?from=2026-01-02T00:00:00Z&to=2026-01-01T00:00:00Z" })
        {
            using var response = await http.GetAsync(url + invalid);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        using var missing = await http.GetAsync($"/api/telemetry/projects/{project}/runs/{Guid.NewGuid()}/events");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
