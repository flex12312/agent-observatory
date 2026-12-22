using System.Data;
using System.Text.Json;
using AgentObservatory.Contracts;
using AgentObservatory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace AgentObservatory.Api.Controllers;

[ApiController]
[Route("api/telemetry")]
public sealed class TelemetryEventsController(ObservatoryDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [HttpPost("events")]
    [RequestSizeLimit(1_048_576)]
    public async Task<IActionResult> Ingest([FromBody] TelemetryBatch batch, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment()) return NotFound();
        var errors = TelemetryBatchValidator.Validate(batch);
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));

        var runIds = batch.Events.Select(x => x.RunId).Distinct().ToArray();
        var knownRuns = await db.Runs.AsNoTracking()
            .CountAsync(x => x.ProjectId == batch.ProjectId && runIds.Contains(x.Id), cancellationToken);
        if (knownRuns != runIds.Length)
            return NotFound(new ProblemDetails { Title = "Run does not exist in this project", Status = 404 });

        await db.Database.OpenConnectionAsync(cancellationToken);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        // Concurrent batches acquire row locks in the same order.
        foreach (var item in batch.Events.OrderBy(item => item.EventId))
        {
            await using var command = new NpgsqlCommand("""
                INSERT INTO telemetry_events (project_id, event_id, run_id, occurred_at, payload)
                VALUES (@project, @event, @run, @occurred, @payload)
                ON CONFLICT (project_id, event_id) DO UPDATE
                  SET event_id = EXCLUDED.event_id
                  WHERE telemetry_events.payload = EXCLUDED.payload
                RETURNING event_id
                """, connection, transaction);
            command.Parameters.AddWithValue("project", batch.ProjectId);
            command.Parameters.AddWithValue("event", item.EventId);
            command.Parameters.AddWithValue("run", item.RunId);
            command.Parameters.AddWithValue("occurred", item.Timestamp);
            command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(item, JsonOptions));
            if (await command.ExecuteScalarAsync(cancellationToken) is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Conflict(new ProblemDetails { Title = "Event ID already exists with different content", Status = 409 });
            }
        }
        await transaction.CommitAsync(cancellationToken);
        return Ok(new { accepted = batch.Events.Count });
    }

}
