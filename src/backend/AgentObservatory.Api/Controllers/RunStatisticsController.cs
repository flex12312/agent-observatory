using System.Text.Json;
using AgentObservatory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgentObservatory.Api.Controllers;

[ApiController]
[Route("api/telemetry/projects/{projectId:guid}/runs/{runId:guid}/statistics")]
public sealed class RunStatisticsController(ObservatoryDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(Guid projectId, Guid runId, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment()) return NotFound();
        if (projectId == Guid.Empty || runId == Guid.Empty) return BadRequest();
        await db.Database.OpenConnectionAsync(cancellationToken);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();

        // One statement gives the run and its aggregates the same database snapshot.
        await using var command = new NpgsqlCommand("""
            WITH scoped AS (
                SELECT occurred_at, event_id, payload->>'type' AS type,
                       payload->>'status' AS status, payload#>>'{usage,model}' AS model,
                       CASE WHEN jsonb_typeof(payload->'durationMs') = 'number'
                            THEN (payload->>'durationMs')::numeric END AS duration_ms,
                       CASE WHEN jsonb_typeof(payload#>'{usage,inputTokens}') = 'number'
                            THEN (payload#>>'{usage,inputTokens}')::numeric END AS input_tokens,
                       CASE WHEN jsonb_typeof(payload#>'{usage,outputTokens}') = 'number'
                            THEN (payload#>>'{usage,outputTokens}')::numeric END AS output_tokens
                FROM telemetry_events WHERE project_id = @project AND run_id = @run
            ), summary AS (
                SELECT count(*) AS event_count,
                       count(*) FILTER (WHERE type = 'error') AS error_count,
                       count(*) FILTER (WHERE type = 'retry') AS retry_count,
                       count(*) FILTER (WHERE status = 'failed' AND type IN
                           ('runFinished', 'agentFinished', 'modelCallFinished', 'toolCallFinished')) AS failed_finished_count,
                       count(*) FILTER (WHERE type = 'modelCallFinished') AS model_call_count,
                       count(*) FILTER (WHERE type = 'toolCallFinished') AS tool_call_count,
                       sum(duration_ms) FILTER (WHERE type = 'modelCallFinished') AS model_duration_ms,
                       count(duration_ms) FILTER (WHERE type = 'modelCallFinished') AS model_duration_reports,
                       sum(duration_ms) FILTER (WHERE type = 'toolCallFinished') AS tool_duration_ms,
                       count(duration_ms) FILTER (WHERE type = 'toolCallFinished') AS tool_duration_reports,
                       sum(input_tokens) FILTER (WHERE type = 'modelCallFinished') AS input_tokens,
                       sum(output_tokens) FILTER (WHERE type = 'modelCallFinished') AS output_tokens,
                       count(input_tokens) FILTER (WHERE type = 'modelCallFinished') AS input_token_reports,
                       count(output_tokens) FILTER (WHERE type = 'modelCallFinished') AS output_token_reports
                FROM scoped
            ), model_rows AS (
                SELECT model, count(*) AS calls, sum(duration_ms) AS duration_ms,
                       count(duration_ms) AS duration_reports, sum(input_tokens) AS input_tokens,
                       count(input_tokens) AS input_token_reports, sum(output_tokens) AS output_tokens,
                       count(output_tokens) AS output_token_reports
                FROM scoped WHERE type = 'modelCallFinished' AND model IS NOT NULL AND model <> ''
                GROUP BY model
            ), model_page AS (
                SELECT * FROM model_rows ORDER BY calls DESC, model COLLATE "C" LIMIT 50
            )
            SELECT jsonb_build_object(
                'runId', r.id, 'status', lower(r.status),
                'runDurationMs', extract(epoch FROM (r.finished_at - r.started_at)) * 1000,
                'reportedRunDurationMs', (SELECT duration_ms FROM scoped WHERE type = 'runFinished'
                    ORDER BY occurred_at DESC, event_id DESC LIMIT 1),
                'eventCount', s.event_count, 'errorCount', s.error_count, 'retryCount', s.retry_count,
                'failedFinishedCount', s.failed_finished_count,
                'modelCallCount', s.model_call_count, 'toolCallCount', s.tool_call_count,
                'modelDurationMs', s.model_duration_ms, 'modelDurationReports', s.model_duration_reports,
                'toolDurationMs', s.tool_duration_ms, 'toolDurationReports', s.tool_duration_reports,
                'inputTokens', s.input_tokens, 'outputTokens', s.output_tokens,
                'inputTokenReports', s.input_token_reports, 'outputTokenReports', s.output_token_reports,
                'models', coalesce((SELECT jsonb_agg(jsonb_build_object(
                    'model', m.model, 'calls', m.calls, 'durationMs', m.duration_ms,
                    'durationReports', m.duration_reports, 'inputTokens', m.input_tokens,
                    'inputTokenReports', m.input_token_reports, 'outputTokens', m.output_tokens,
                    'outputTokenReports', m.output_token_reports)
                    ORDER BY m.calls DESC, m.model COLLATE "C") FROM model_page m), '[]'::jsonb),
                'hasMoreModels', (SELECT count(*) > 50 FROM model_rows))
            FROM runs r CROSS JOIN summary s
            WHERE r.project_id = @project AND r.id = @run
            """, connection);
        command.Parameters.AddWithValue("project", projectId);
        command.Parameters.AddWithValue("run", runId);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        if (result is null) return NotFound();
        using var document = JsonDocument.Parse((string)result);
        return Ok(document.RootElement.Clone());
    }
}
