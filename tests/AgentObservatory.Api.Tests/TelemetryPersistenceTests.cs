using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace AgentObservatory.Api.Tests;

public sealed class TelemetryPersistenceTests
{
    [Fact]
    [Trait("Category", "Database")]
    public async Task Events_are_persisted_retried_and_conflicting_batches_rolled_back()
    {
        await using var database = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await database.StartAsync();
        await ProjectRunDatabase.ApplyAsync(database.GetConnectionString(),
            "001_telemetry_events.sql", "002_projects_runs.sql", "003_telemetry_run_fk.sql");
        using var factory = new BackendFactory(database.GetConnectionString());
        using var client = factory.CreateClient();
        var batch = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "run.json")))!;
        var projectId = (string)batch["projectId"]!;
        var runId = (string)batch["events"]![0]!["runId"]!;
        var endpoint = $"/api/telemetry/projects/{projectId}/runs/{runId}/events";
        using var createdProject = await client.PostAsJsonAsync("/api/projects", new { id = projectId, name = "Demo" });
        Assert.Equal(HttpStatusCode.Created, createdProject.StatusCode);
        using var createdRun = await client.PostAsJsonAsync($"/api/projects/{projectId}/runs", new { id = runId });
        Assert.Equal(HttpStatusCode.Created, createdRun.StatusCode);

        using var emptyHistory = await client.GetAsync(endpoint);
        Assert.Equal(HttpStatusCode.OK, emptyHistory.StatusCode);
        var empty = await emptyHistory.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Empty(empty!["events"]!.AsArray());

        var reordered = batch.DeepClone();
        var reversedEvents = reordered["events"]!.AsArray().Reverse().Select(item => item!.DeepClone());
        reordered["events"] = new JsonArray(reversedEvents.ToArray());

        var requests = await Task.WhenAll(
            client.PostAsJsonAsync("/api/telemetry/events", batch),
            client.PostAsJsonAsync("/api/telemetry/events", reordered));
        Assert.All(requests, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        foreach (var response in requests) response.Dispose();
        var result = await client.GetFromJsonAsync<JsonNode>(endpoint);
        Assert.Equal(14, result!["events"]!.AsArray().Count);
        Assert.False((bool)result["hasMore"]!);

        // The first event is new; the second reuses an ID with different content.
        var conflicting = batch.DeepClone();
        conflicting["events"]![0]!["eventId"] = Guid.NewGuid().ToString();
        conflicting["events"]![1]!["name"] = "changed";
        using var conflict = await client.PostAsJsonAsync("/api/telemetry/events", conflicting);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        result = await client.GetFromJsonAsync<JsonNode>(endpoint);
        Assert.Equal(14, result!["events"]!.AsArray().Count);

        var otherId = Guid.NewGuid();
        using var otherProject = await client.PostAsJsonAsync("/api/projects", new { id = otherId, name = "Other" });
        Assert.Equal(HttpStatusCode.Created, otherProject.StatusCode);
        using var unknownHistory = await client.GetAsync($"/api/telemetry/projects/{otherId}/runs/{runId}/events");
        Assert.Equal(HttpStatusCode.NotFound, unknownHistory.StatusCode);
        var wrongProject = batch.DeepClone();
        wrongProject["projectId"] = otherId.ToString();
        using var wrong = await client.PostAsJsonAsync("/api/telemetry/events", wrongProject);
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);

        var mixed = batch.DeepClone();
        mixed["events"]![0]!["eventId"] = Guid.NewGuid().ToString();
        mixed["events"]![1]!["runId"] = Guid.NewGuid().ToString();
        using var unknownRun = await client.PostAsJsonAsync("/api/telemetry/events", mixed);
        Assert.Equal(HttpStatusCode.NotFound, unknownRun.StatusCode);
        result = await client.GetFromJsonAsync<JsonNode>(endpoint);
        Assert.Equal(14, result!["events"]!.AsArray().Count);

        using var complete = await client.PostAsJsonAsync($"/api/projects/{projectId}/runs/{runId}/complete",
            new { status = "succeeded" });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        // Delivery may arrive after the run is complete.
        using var late = await client.PostAsJsonAsync("/api/telemetry/events", batch);
        Assert.Equal(HttpStatusCode.OK, late.StatusCode);

        using var restartedFactory = new BackendFactory(database.GetConnectionString());
        using var restartedClient = restartedFactory.CreateClient();
        var afterRestart = await restartedClient.GetFromJsonAsync<JsonNode>(endpoint);
        Assert.Equal(14, afterRestart!["events"]!.AsArray().Count);
    }

    [Fact]
    public async Task Storage_endpoints_are_unavailable_in_production()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Database", "Host=127.0.0.1;Port=1;Database=test;Username=test;Password=test");
        });
        using var client = factory.CreateClient();
        var batch = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "run.json")))!;
        using var post = await client.PostAsJsonAsync("/api/telemetry/events", batch);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        using var get = await client.GetAsync($"/api/telemetry/projects/{Guid.NewGuid()}/runs/{Guid.NewGuid()}/events");
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
    }
}
