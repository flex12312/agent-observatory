using AgentObservatory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace AgentObservatory.Api.Tests;

public sealed class TelemetryRunMigrationTests
{
    [Fact]
    [Trait("Category", "Database")]
    public async Task Foreign_key_migration_preserves_events_received_after_previous_migration()
    {
        await using var database = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await database.StartAsync();
        var connectionString = database.GetConnectionString();
        await ProjectRunDatabase.ApplyAsync(connectionString, "001_telemetry_events.sql", "002_projects_runs.sql");

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var project = Guid.NewGuid();
        var run = Guid.NewGuid();
        await using (var seed = new NpgsqlCommand("""
            INSERT INTO telemetry_events (project_id, event_id, run_id, occurred_at, payload)
            VALUES (@project, gen_random_uuid(), @run, now(), '{"type":"runStarted"}')
            """, connection))
        {
            seed.Parameters.AddWithValue("project", project);
            seed.Parameters.AddWithValue("run", run);
            await seed.ExecuteNonQueryAsync();
        }

        await ProjectRunDatabase.ApplyAsync(connectionString, "003_telemetry_run_fk.sql");
        var options = new DbContextOptionsBuilder<ObservatoryDbContext>().UseNpgsql(connectionString).Options;
        await using var db = new ObservatoryDbContext(options);
        Assert.True(await db.Projects.AnyAsync(x => x.Id == project));
        Assert.True(await db.Runs.AnyAsync(x => x.ProjectId == project && x.Id == run));

        await using var count = new NpgsqlCommand("SELECT count(*) FROM telemetry_events", connection);
        Assert.Equal(1L, (long)(await count.ExecuteScalarAsync())!);

        await using var orphan = new NpgsqlCommand("""
            INSERT INTO telemetry_events (project_id, event_id, run_id, occurred_at, payload)
            VALUES (@project, gen_random_uuid(), gen_random_uuid(), now(), '{}')
            """, connection);
        orphan.Parameters.AddWithValue("project", project);
        var error = await Assert.ThrowsAsync<PostgresException>(() => orphan.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
    }
}
