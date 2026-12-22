using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AgentObservatory.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Xunit;

namespace AgentObservatory.Api.Tests;

public sealed class RunStatisticsTests
{
    [Fact]
    [Trait("Category", "Database")]
    public async Task AggregatesEntireRunAndPreservesUnknownTokenCounts()
    {
        await using var database = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await database.StartAsync();
        await ProjectRunDatabase.ApplyAsync(database.GetConnectionString(),
            "001_telemetry_events.sql", "002_projects_runs.sql", "003_telemetry_run_fk.sql");
        using var factory = new BackendFactory(database.GetConnectionString());
        using var http = factory.CreateClient();

        var batch = JsonSerializer.Deserialize<TelemetryBatch>(
            await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "run.json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var project = batch.ProjectId;
        var run = batch.Events[0].RunId;
        var other = Guid.NewGuid();
        var empty = Guid.NewGuid();

        async Task Create(Guid owner, Guid runId)
        {
            using var created = await http.PostAsJsonAsync($"/api/projects/{owner}/runs", new { id = runId });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
        foreach (var owner in new[] { project, other })
        {
            using var created = await http.PostAsJsonAsync("/api/projects", new { id = owner, name = "Statistics" });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
        await Create(project, run);
        await Create(project, empty);
        await Create(other, run);

        var model = batch.Events.Single(e => e.Type == TelemetryEventType.ModelCallFinished);
        var unknown = model with
        {
            EventId = Guid.NewGuid(), OperationId = Guid.NewGuid(), DurationMs = 50,
            Usage = new ModelUsage { Model = "other-model" }
        };
        var zero = model with
        {
            EventId = Guid.NewGuid(), OperationId = Guid.NewGuid(), DurationMs = null,
            Usage = new ModelUsage { Model = "sample-model", InputTokens = 0 }
        };
        var items = batch.Events.Concat(new[] { unknown, zero }).ToArray();
        using var first = await http.PostAsJsonAsync("/api/telemetry/events", batch with { Events = items });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var repeated = await http.PostAsJsonAsync("/api/telemetry/events", batch with { Events = items });
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        using var foreign = await http.PostAsJsonAsync("/api/telemetry/events", batch with { ProjectId = other, Events = new[] { unknown } });
        Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);

        string Url(Guid owner, Guid id) => $"/api/telemetry/projects/{owner}/runs/{id}/statistics";
        var stats = await http.GetFromJsonAsync<JsonElement>(Url(project, run));
        Assert.Equal("running", stats.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, stats.GetProperty("runDurationMs").ValueKind);
        Assert.Equal(13000, stats.GetProperty("reportedRunDurationMs").GetDouble());
        Assert.Equal(16, stats.GetProperty("eventCount").GetInt64());
        Assert.Equal(1, stats.GetProperty("errorCount").GetInt64());
        Assert.Equal(1, stats.GetProperty("retryCount").GetInt64());
        Assert.Equal(1, stats.GetProperty("failedFinishedCount").GetInt64());
        Assert.Equal(3, stats.GetProperty("modelCallCount").GetInt64());
        Assert.Equal(2, stats.GetProperty("toolCallCount").GetInt64());
        Assert.Equal(1050, stats.GetProperty("modelDurationMs").GetDouble());
        Assert.Equal(2, stats.GetProperty("modelDurationReports").GetInt64());
        Assert.Equal(3000, stats.GetProperty("toolDurationMs").GetDouble());
        Assert.Equal(120, stats.GetProperty("inputTokens").GetInt64());
        Assert.Equal(40, stats.GetProperty("outputTokens").GetInt64());
        Assert.Equal(2, stats.GetProperty("inputTokenReports").GetInt64());
        Assert.Equal(1, stats.GetProperty("outputTokenReports").GetInt64());
        var models = stats.GetProperty("models").EnumerateArray().ToArray();
        Assert.Equal(2, models.Length);
        Assert.Equal("sample-model", models[0].GetProperty("model").GetString());
        Assert.Equal(2, models[0].GetProperty("calls").GetInt64());
        Assert.Equal("other-model", models[1].GetProperty("model").GetString());
        Assert.Equal(JsonValueKind.Null, models[1].GetProperty("inputTokens").ValueKind);
        Assert.Equal(0, models[1].GetProperty("inputTokenReports").GetInt64());
        Assert.False(stats.GetProperty("hasMoreModels").GetBoolean());

        var noEvents = await http.GetFromJsonAsync<JsonElement>(Url(project, empty));
        Assert.Equal(0, noEvents.GetProperty("eventCount").GetInt64());
        Assert.Equal(JsonValueKind.Null, noEvents.GetProperty("inputTokens").ValueKind);
        Assert.Empty(noEvents.GetProperty("models").EnumerateArray());
        var otherStats = await http.GetFromJsonAsync<JsonElement>(Url(other, run));
        Assert.Equal(1, otherStats.GetProperty("eventCount").GetInt64());
        using var missing = await http.GetAsync(Url(other, empty));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        using var completed = await http.PostAsJsonAsync($"/api/projects/{project}/runs/{run}/complete",
            new { status = "succeeded" });
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        stats = await http.GetFromJsonAsync<JsonElement>(Url(project, run));
        Assert.Equal("succeeded", stats.GetProperty("status").GetString());
        Assert.True(stats.GetProperty("runDurationMs").GetDouble() >= 0);
    }

    [Fact]
    public async Task StatisticsAreUnavailableInProduction()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Database", "Host=127.0.0.1;Port=1;Database=test;Username=test;Password=test");
        });
        using var http = factory.CreateClient();
        using var response = await http.GetAsync($"/api/telemetry/projects/{Guid.NewGuid()}/runs/{Guid.NewGuid()}/statistics");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
