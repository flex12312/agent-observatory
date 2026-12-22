using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using AgentObservatory.Contracts;
using AgentObservatory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgentObservatory.Api.Controllers;

public sealed class EventQuery
{
    [Range(1, 100)]
    public int Limit { get; set; } = 100;
    [StringLength(64)]
    public string? Type { get; set; }
    [StringLength(64)]
    public string? Status { get; set; }
    [StringLength(64)]
    public string? From { get; set; }
    [StringLength(64)]
    public string? To { get; set; }
    [StringLength(200)]
    public string? Q { get; set; }
    [StringLength(100)]
    public string? Cursor { get; set; }
}

[ApiController]
[Route("api/telemetry/projects/{projectId:guid}/runs/{runId:guid}/events")]
public sealed class TelemetryHistoryController(ObservatoryDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    private static readonly HashSet<string> Types = Enum.GetNames<TelemetryEventType>()
        .Select(JsonNamingPolicy.CamelCase.ConvertName).ToHashSet(StringComparer.Ordinal);
    private static readonly HashSet<string> Statuses = Enum.GetNames<TelemetryStatus>()
        .Select(JsonNamingPolicy.CamelCase.ConvertName).ToHashSet(StringComparer.Ordinal);

    [HttpGet]
    public async Task<IActionResult> Get(Guid projectId, Guid runId, [FromQuery] EventQuery query,
        CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment()) return NotFound();
        if (projectId == Guid.Empty || runId == Guid.Empty) return BadRequest();

        if (query.Type is not null && !Types.Contains(query.Type))
            ModelState.AddModelError("type", "Unknown event type.");
        if (query.Status is not null && !Statuses.Contains(query.Status))
            ModelState.AddModelError("status", "Unknown event status.");
        var from = ParseTime(query.From, "from");
        var to = ParseTime(query.To, "to");
        if (from is not null && to is not null && from >= to)
            ModelState.AddModelError("to", "End of range must be after its start.");
        EventCursor? cursor = null;
        if (query.Cursor is not null)
        {
            if (EventCursor.TryParse(query.Cursor, out var parsed)) cursor = parsed;
            else ModelState.AddModelError("cursor", "Invalid page cursor.");
        }
        if (!ModelState.IsValid) return ValidationProblem(ModelState);
        if (!await db.Runs.AnyAsync(x => x.ProjectId == projectId && x.Id == runId, cancellationToken))
            return NotFound();

        await db.Database.OpenConnectionAsync(cancellationToken);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var command = new NpgsqlCommand { Connection = connection };
        var conditions = new List<string> { "project_id = @project", "run_id = @run" };
        command.Parameters.AddWithValue("project", projectId);
        command.Parameters.AddWithValue("run", runId);
        void Filter(string sql, string parameter, object value)
        {
            conditions.Add(sql);
            command.Parameters.AddWithValue(parameter, value);
        }

        if (query.Type is not null) Filter("payload->>'type' = @type", "type", query.Type);
        if (query.Status is not null) Filter("payload->>'status' = @status", "status", query.Status);
        if (from is { } start) Filter("occurred_at >= @from", "from", start);
        if (to is { } end) Filter("occurred_at < @to", "to", end);
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            // Literal substring, not an SQL wildcard pattern. Search is scoped to the run.
            Filter("""
                (strpos(lower(coalesce(payload->>'name', '')), lower(@q)) > 0
                 OR strpos(lower(coalesce(payload#>>'{usage,model}', '')), lower(@q)) > 0
                 OR strpos(lower(coalesce(payload#>>'{metadata,code}', '')), lower(@q)) > 0
                 OR strpos(event_id::text, lower(@q)) > 0
                 OR strpos(lower(coalesce(payload->>'operationId', '')), lower(@q)) > 0)
                """, "q", query.Q.Trim());
        }
        if (cursor is { } after)
        {
            conditions.Add("(occurred_at, event_id) > (@afterTime, @afterId)");
            command.Parameters.AddWithValue("afterTime", after.OccurredAt);
            command.Parameters.AddWithValue("afterId", after.EventId);
        }

        // All clauses above are fixed SQL; user-supplied values are parameters.
        command.CommandText = "SELECT payload, occurred_at, event_id FROM telemetry_events WHERE " +
            string.Join(" AND ", conditions) + " ORDER BY occurred_at, event_id LIMIT @limit";
        command.Parameters.AddWithValue("limit", query.Limit + 1);
        var events = new List<JsonElement>();
        var last = default(EventCursor);
        var hasMore = false;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (events.Count == query.Limit)
            {
                hasMore = true;
                break;
            }
            using var document = JsonDocument.Parse(reader.GetString(0));
            events.Add(document.RootElement.Clone());
            // Use the database timestamp (microsecond precision), not the JSON timestamp.
            last = new EventCursor(reader.GetFieldValue<DateTimeOffset>(1), reader.GetGuid(2));
        }
        return Ok(new { events, hasMore, nextCursor = hasMore ? last.ToString() : null });
    }

    private DateTimeOffset? ParseTime(string? value, string field)
    {
        if (value is null) return null;
        if (EventCursor.TryParseUtc(value, out var date)) return date;
        ModelState.AddModelError(field, "Expected an ISO 8601 UTC timestamp.");
        return null;
    }
}

internal readonly record struct EventCursor(DateTimeOffset OccurredAt, Guid EventId)
{
    internal static bool TryParseUtc(string value, out DateTimeOffset result)
    {
        result = default;
        if (!(value.EndsWith('Z') || value.EndsWith("+00:00", StringComparison.Ordinal))) return false;
        return DateTimeOffset.TryParseExact(value,
            ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],
            CultureInfo.InvariantCulture, DateTimeStyles.None, out result)
            && result.Offset == TimeSpan.Zero && result != default && result.Ticks % 10 == 0;
    }

    internal static bool TryParse(string value, out EventCursor cursor)
    {
        cursor = default;
        var parts = value.Split('|');
        if (parts.Length != 2 || !TryParseUtc(parts[0], out var time) ||
            !Guid.TryParseExact(parts[1], "D", out var id) || id == Guid.Empty) return false;
        cursor = new EventCursor(time, id);
        return true;
    }

    public override string ToString() => OccurredAt.ToString("O", CultureInfo.InvariantCulture) + "|" + EventId.ToString("D");
}
