using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace AgentObservatory.Api.Tests;

public sealed class AuthApiTests
{
    [Fact]
    [Trait("Category", "Database")]
    public async Task RegistrationLoginAndLockoutUseIdentity()
    {
        await using var database = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await database.StartAsync();
        await ProjectRunDatabase.ApplyAsync(database.GetConnectionString(),
            "001_telemetry_events.sql", "002_projects_runs.sql", "003_telemetry_run_fk.sql",
            "004_telemetry_filter_indexes.sql", "005_identity_users.sql");
        using var factory = new BackendFactory(database.GetConnectionString());
        using var http = factory.CreateClient();
        const string password = "Local-Test-Password!42";
        var credentials = new { userName = "demo-account", password };
        using var missing = await http.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        using var weak = await http.PostAsJsonAsync("/api/auth/register", new { userName = "weak", password = "abc" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

        using var registration = await http.PostAsJsonAsync("/api/auth/register", credentials);
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        var account = await registration.Content.ReadFromJsonAsync<JsonElement>();
        var userId = account.GetProperty("id").GetGuid();
        Assert.Equal("demo-account", account.GetProperty("userName").GetString());
        Assert.False(account.TryGetProperty("passwordHash", out _));

        using var duplicate = await http.PostAsJsonAsync("/api/auth/register", new { userName = "DEMO-ACCOUNT", password });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var incorrect = await http.PostAsJsonAsync("/api/auth/login", new { userName = "demo-account", password = "Incorrect-Password!77" });
        Assert.Equal(HttpStatusCode.Unauthorized, incorrect.StatusCode);
        using var unknown = await http.PostAsJsonAsync("/api/auth/login", new { userName = "unknown", password });
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);

        using var login = await http.PostAsJsonAsync("/api/auth/login", credentials);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True(login.Headers.CacheControl?.NoStore);
        var tokens = await login.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken = tokens.GetProperty("accessToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(accessToken));
        Assert.Equal(1800, tokens.GetProperty("expiresIn").GetInt64());
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var me = await http.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(userId, me.GetProperty("id").GetGuid());
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid");
        using var invalid = await http.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        http.DefaultRequestHeaders.Authorization = null;

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var failed = await http.PostAsJsonAsync("/api/auth/login",
                new { userName = "demo-account", password = "Incorrect-Password!77" });
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }
        using var locked = await http.PostAsJsonAsync("/api/auth/login", credentials);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);

        await using var connection = new NpgsqlConnection(database.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""SELECT "PasswordHash" FROM "AspNetUsers" WHERE "Id" = @id""", connection);
        command.Parameters.AddWithValue("id", userId);
        var hash = (string)(await command.ExecuteScalarAsync())!;
        Assert.NotEmpty(hash);
        Assert.NotEqual(password, hash);
    }

    [Fact]
    public async Task RegistrationRemainsUnavailableOutsideDevelopment()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Database", "Host=127.0.0.1;Port=1;Database=test;Username=test;Password=test");
        });
        using var http = factory.CreateClient();
        using var response = await http.PostAsJsonAsync("/api/auth/register", new { userName = "demo", password = "Local-Test-Password!42" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
