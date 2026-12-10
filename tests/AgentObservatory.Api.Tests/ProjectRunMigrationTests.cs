using AgentObservatory.Domain;
using AgentObservatory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace AgentObservatory.Api.Tests;

public sealed class ProjectRunMigrationTests
{
    [Fact]
    [Trait("Category", "Database")]
    public async Task Existing_events_are_preserved_and_runs_are_scoped_by_project()
    {
        await using var database = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await database.StartAsync();
        await using var connection = new NpgsqlConnection(database.GetConnectionString());
        await connection.OpenAsync();
        await ApplyAsync(connection, "001_telemetry_events.sql");

        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var run = Guid.NewGuid();
        await using (var seed = new NpgsqlCommand("""
            INSERT INTO telemetry_events (project_id, event_id, run_id, occurred_at, payload)
            VALUES (@first, gen_random_uuid(), @run, '2026-01-01T10:00:00Z', '{"type":"runStarted"}'),
                   (@first, gen_random_uuid(), @run, '2026-01-01T10:01:00Z', '{"type":"runFinished","status":"succeeded"}'),
                   (@second, gen_random_uuid(), @run, '2026-01-01T10:00:00Z', '{"type":"runStarted"}')
            """, connection))
        {
            seed.Parameters.AddWithValue("first", first);
            seed.Parameters.AddWithValue("second", second);
            seed.Parameters.AddWithValue("run", run);
            await seed.ExecuteNonQueryAsync();
        }

        await ApplyAsync(connection, "002_projects_runs.sql");

        var options = new DbContextOptionsBuilder<ObservatoryDbContext>()
            .UseNpgsql(database.GetConnectionString()).Options;
        await using var db = new ObservatoryDbContext(options);
        Assert.Equal(2, await db.Projects.CountAsync());
        Assert.Equal(2, await db.Runs.CountAsync());

        var completed = await db.Runs.SingleAsync(x => x.ProjectId == first && x.Id == run);
        Assert.Equal(RunStatus.Succeeded, completed.Status);
        Assert.NotNull(completed.FinishedAt);
        var running = await db.Runs.SingleAsync(x => x.ProjectId == second && x.Id == run);
        Assert.Equal(RunStatus.Running, running.Status);
        Assert.Null(running.FinishedAt);

        await using var count = new NpgsqlCommand("SELECT count(*) FROM telemetry_events", connection);
        Assert.Equal(3L, (long)(await count.ExecuteScalarAsync())!);
    }

    private static async Task ApplyAsync(NpgsqlConnection connection, string file)
    {
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
