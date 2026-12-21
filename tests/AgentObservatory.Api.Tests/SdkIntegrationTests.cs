using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AgentObservatory.Contracts;
using AgentObservatory.Sdk;
using Testcontainers.PostgreSql;
using Xunit;

namespace AgentObservatory.Api.Tests;

public sealed class SdkIntegrationTests
{
    [Fact]
    [Trait("Category", "Database")]
    public async Task SdkPersistsEventsAndRetriesLostResponseWithoutDuplicates()
    {
        await using var database = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await database.StartAsync();
        await ProjectRunDatabase.ApplyAsync(database.GetConnectionString(),
            "001_telemetry_events.sql", "002_projects_runs.sql", "003_telemetry_run_fk.sql");

        using var factory = new BackendFactory(database.GetConnectionString());
        var handler = new DropFirstTelemetryResponseHandler();
        using var http = factory.CreateDefaultClient(handler);
        var projectId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        using var project = await http.PostAsJsonAsync("/api/projects", new { id = projectId, name = "SDK test" });
        Assert.Equal(HttpStatusCode.Created, project.StatusCode);
        using var run = await http.PostAsJsonAsync($"/api/projects/{projectId}/runs", new { id = runId });
        Assert.Equal(HttpStatusCode.Created, run.StatusCode);

        await using var sdk = new AgentObservatoryClient(http, new ObservatoryOptions
        {
            CollectorUri = http.BaseAddress!,
            ProjectId = projectId,
            BatchSize = 2,
            FlushInterval = TimeSpan.FromSeconds(30),
            RequestTimeout = TimeSpan.FromSeconds(15),
            ShutdownTimeout = TimeSpan.FromSeconds(20),
            InitialRetryDelay = TimeSpan.FromMilliseconds(10)
        });
        var agent = Guid.NewGuid();
        var operation = Guid.NewGuid();
        TelemetryEvent[] events =
        [
            TelemetryEvents.RunStarted(runId),
            TelemetryEvents.AgentStarted(runId, agent, runId, agent, "Worker"),
            TelemetryEvents.ModelCallStarted(runId, operation, agent, agent),
            TelemetryEvents.ModelCallFinished(runId, operation, agent, agent,
                TelemetryStatus.Succeeded, 12, new ModelUsage { Model = "demo", InputTokens = 2 }),
            TelemetryEvents.AgentFinished(runId, agent, runId, agent, TelemetryStatus.Succeeded),
            TelemetryEvents.RunFinished(runId, TelemetryStatus.Succeeded)
        ];
        foreach (var item in events) Assert.True(sdk.TryTrack(item));
        await sdk.StopAsync();
        Assert.Equal(new DeliveryStatistics(6, 6, 0, 0), sdk.Statistics);
        Assert.Equal(4, handler.TelemetryRequests);

        using var complete = await http.PostAsJsonAsync($"/api/projects/{projectId}/runs/{runId}/complete",
            new { status = "succeeded" });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        var history = await http.GetFromJsonAsync<JsonNode>(
            $"/api/telemetry/projects/{projectId}/runs/{runId}/events");
        var stored = history!["events"]!.AsArray();
        Assert.Equal(events.Length, stored.Count);
        Assert.Equal(events.Select(e => e.EventId).Order(),
            stored.Select(e => Guid.Parse((string)e!["eventId"]!)).Order());
        Assert.Contains(stored, e => (string?)e!["type"] == "modelCallFinished" &&
            (long?)e["usage"]!["inputTokens"] == 2);
    }

    private sealed class DropFirstTelemetryResponseHandler : DelegatingHandler
    {
        private int _requests;
        public int TelemetryRequests => Volatile.Read(ref _requests);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri?.AbsolutePath != "/api/telemetry/events")
                return await base.SendAsync(request, ct);

            var attempt = Interlocked.Increment(ref _requests);
            var response = await base.SendAsync(request, ct);
            if (attempt == 1 && response.IsSuccessStatusCode)
            {
                response.Dispose();
                throw new HttpRequestException("Simulated lost response after Collector committed the batch.");
            }
            return response;
        }
    }
}
