using Npgsql;
using Testcontainers.PostgreSql;

namespace AgentObservatory.Api.Tests;

internal static class ProjectRunDatabase
{
    internal static async Task ApplyAsync(string connectionString, params string[] files)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        foreach (var file in files)
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
