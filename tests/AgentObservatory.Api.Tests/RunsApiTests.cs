using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Xunit;

namespace AgentObservatory.Api.Tests;

public sealed class RunsApiTests
{
    [Fact]
    [Trait("Category", "Database")]
    public async Task Runs_are_scoped_by_project_and_can_only_finish_once()
    {
        await using var database = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await database.StartAsync();
        await ProjectRunDatabase.ApplyAsync(database.GetConnectionString(),
            "001_telemetry_events.sql", "002_projects_runs.sql");
        using var factory = new BackendFactory(database.GetConnectionString());
        using var client = factory.CreateClient();

        var project = Guid.NewGuid();
        var otherProject = Guid.NewGuid();
        foreach (var id in new[] { project, otherProject })
        {
            using var createdProject = await client.PostAsJsonAsync("/api/projects", new { id, name = "Demo" });
            Assert.Equal(HttpStatusCode.Created, createdProject.StatusCode);
        }

        var run = Guid.NewGuid();
        var runs = $"/api/projects/{project}/runs";
        var url = $"{runs}/{run}";
        var otherUrl = $"/api/projects/{otherProject}/runs/{run}";

        using var created = await client.PostAsJsonAsync(runs, new { id = run });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var running = await created.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal("running", (string?)running!["status"]);
        Assert.Null(running["finishedAt"]);
        Assert.NotNull(created.Headers.Location);

        using var duplicate = await client.PostAsJsonAsync(runs, new { id = run });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var missing = await client.GetAsync(otherUrl);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var missingProject = await client.PostAsJsonAsync($"/api/projects/{Guid.NewGuid()}/runs", new { });
        Assert.Equal(HttpStatusCode.NotFound, missingProject.StatusCode);
        using var otherRun = await client.PostAsJsonAsync($"/api/projects/{otherProject}/runs", new { id = run });
        Assert.Equal(HttpStatusCode.Created, otherRun.StatusCode);

        using var invalid = await client.PostAsJsonAsync(url + "/complete", new { status = "running" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var results = await Task.WhenAll(
            client.PostAsJsonAsync(url + "/complete", new { status = "succeeded" }),
            client.PostAsJsonAsync(url + "/complete", new { status = "failed" }));
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(results, x => x.StatusCode == HttpStatusCode.Conflict);
        foreach (var result in results) result.Dispose();

        var completed = await client.GetFromJsonAsync<JsonNode>(url);
        var status = (string)completed!["status"]!;
        Assert.Contains(status, new[] { "succeeded", "failed" });
        var finishedAt = (string)completed["finishedAt"]!;
        using var retry = await client.PostAsJsonAsync(url + "/complete", new { status });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var retried = await retry.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal(finishedAt, (string?)retried!["finishedAt"]);

        var other = await client.GetFromJsonAsync<JsonNode>(otherUrl);
        Assert.Equal("running", (string?)other!["status"]);
        var list = await client.GetFromJsonAsync<JsonNode>(runs);
        Assert.Single(list!["runs"]!.AsArray());
        Assert.False((bool)list["hasMore"]!);
    }

    [Fact]
    public async Task Runs_api_is_unavailable_in_production()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Database", "Host=127.0.0.1;Port=1;Database=test;Username=test;Password=test");
        });
        using var client = factory.CreateClient();
        var url = $"/api/projects/{Guid.NewGuid()}/runs";
        using var list = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);
        using var create = await client.PostAsJsonAsync(url, new { });
        Assert.Equal(HttpStatusCode.NotFound, create.StatusCode);
    }
}
