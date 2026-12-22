using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Xunit;

namespace AgentObservatory.Api.Tests;

public sealed class ProjectsApiTests
{
    [Fact]
    [Trait("Category", "Database")]
    public async Task Projects_can_be_created_read_and_listed()
    {
        await using var database = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await database.StartAsync();
        await ProjectRunDatabase.ApplyAsync(database.GetConnectionString(),
            "001_telemetry_events.sql", "002_projects_runs.sql");
        using var factory = new BackendFactory(database.GetConnectionString());
        using var client = factory.CreateClient();

        var id = Guid.NewGuid();
        using var created = await client.PostAsJsonAsync("/api/projects", new { id, name = "  Demo  " });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var project = await created.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal(id.ToString(), (string?)project!["id"]);
        Assert.Equal("Demo", (string?)project["name"]);
        Assert.NotNull(created.Headers.Location);

        using var duplicate = await client.PostAsJsonAsync("/api/projects", new { id, name = "Other" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var stored = await client.GetFromJsonAsync<JsonNode>(created.Headers.Location!);
        Assert.Equal("Demo", (string?)stored!["name"]);

        using var another = await client.PostAsJsonAsync("/api/projects", new { name = "Second" });
        Assert.Equal(HttpStatusCode.Created, another.StatusCode);
        var page = await client.GetFromJsonAsync<JsonNode>("/api/projects?limit=1");
        Assert.Single(page!["projects"]!.AsArray());
        Assert.True((bool)page["hasMore"]!);
        var next = await client.GetFromJsonAsync<JsonNode>("/api/projects?skip=1&limit=1");
        Assert.Single(next!["projects"]!.AsArray());
        Assert.False((bool)next["hasMore"]!);
        Assert.NotEqual((string?)page["projects"]![0]!["id"], (string?)next["projects"]![0]!["id"]);

        using var missing = await client.GetAsync($"/api/projects/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var invalid = await client.PostAsJsonAsync("/api/projects", new { name = " " });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var invalidPage = await client.GetAsync("/api/projects?limit=101");
        Assert.Equal(HttpStatusCode.BadRequest, invalidPage.StatusCode);
    }

    [Fact]
    public async Task Projects_api_is_unavailable_in_production()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Database", "Host=127.0.0.1;Port=1;Database=test;Username=test;Password=test");
        });
        using var client = factory.CreateClient();
        using var get = await client.GetAsync("/api/projects");
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        using var post = await client.PostAsJsonAsync("/api/projects", new { name = "Demo" });
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }
}
