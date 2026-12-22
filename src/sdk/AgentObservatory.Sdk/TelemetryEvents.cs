using System.Text.Json;
using AgentObservatory.Contracts;

namespace AgentObservatory.Sdk;

public static class TelemetryEvents
{
    public static TelemetryEvent RunStarted(Guid runId) =>
        Create(runId, runId, TelemetryEventType.RunStarted, TelemetryStatus.Running);

    public static TelemetryEvent RunFinished(Guid runId, TelemetryStatus status, double? durationMs = null) =>
        Finish(runId, runId, TelemetryEventType.RunFinished, status, durationMs);

    public static TelemetryEvent AgentStarted(Guid runId, Guid operationId, Guid parentId, Guid agentId, string? name = null) =>
        Create(runId, operationId, TelemetryEventType.AgentStarted, TelemetryStatus.Running, parentId, agentId, name);

    public static TelemetryEvent AgentFinished(Guid runId, Guid operationId, Guid parentId, Guid agentId,
        TelemetryStatus status, double? durationMs = null, string? name = null) =>
        Finish(runId, operationId, TelemetryEventType.AgentFinished, status, durationMs, parentId, agentId, name);

    public static TelemetryEvent ModelCallStarted(Guid runId, Guid operationId, Guid parentId, Guid agentId, string? name = null) =>
        Create(runId, operationId, TelemetryEventType.ModelCallStarted, TelemetryStatus.Running, parentId, agentId, name);

    public static TelemetryEvent ModelCallFinished(Guid runId, Guid operationId, Guid parentId, Guid agentId,
        TelemetryStatus status, double? durationMs = null, ModelUsage? usage = null)
    {
        if (usage is not null && (string.IsNullOrWhiteSpace(usage.Model) || usage.InputTokens < 0 || usage.OutputTokens < 0))
            throw new ArgumentException("Invalid model usage.", nameof(usage));
        return Finish(runId, operationId, TelemetryEventType.ModelCallFinished, status, durationMs, parentId, agentId)
            with { Usage = usage };
    }

    public static TelemetryEvent ToolCallStarted(Guid runId, Guid operationId, Guid parentId, Guid agentId, string? name = null) =>
        Create(runId, operationId, TelemetryEventType.ToolCallStarted, TelemetryStatus.Running, parentId, agentId, name);

    public static TelemetryEvent ToolCallFinished(Guid runId, Guid operationId, Guid parentId, Guid agentId,
        TelemetryStatus status, double? durationMs = null, string? name = null) =>
        Finish(runId, operationId, TelemetryEventType.ToolCallFinished, status, durationMs, parentId, agentId, name);

    public static TelemetryEvent Error(Guid runId, Guid operationId, string code, Guid? parentId = null, Guid? agentId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        return Create(runId, operationId, TelemetryEventType.Error, TelemetryStatus.Failed, parentId, agentId)
            with { Metadata = new Dictionary<string, JsonElement> { ["code"] = JsonSerializer.SerializeToElement(code) } };
    }

    public static TelemetryEvent Retry(Guid runId, Guid operationId, int attempt, Guid nextOperationId,
        Guid? parentId = null, Guid? agentId = null)
    {
        if (attempt < 2) throw new ArgumentOutOfRangeException(nameof(attempt));
        if (nextOperationId == Guid.Empty || nextOperationId == operationId)
            throw new ArgumentException("Retry requires a new operation ID.", nameof(nextOperationId));
        return Create(runId, operationId, TelemetryEventType.Retry, TelemetryStatus.Running, parentId, agentId)
            with
            {
                Metadata = new Dictionary<string, JsonElement>
                {
                    ["attempt"] = JsonSerializer.SerializeToElement(attempt),
                    ["nextOperationId"] = JsonSerializer.SerializeToElement(nextOperationId)
                }
            };
    }

    private static TelemetryEvent Finish(Guid runId, Guid operationId, TelemetryEventType type,
        TelemetryStatus status, double? durationMs, Guid? parentId = null, Guid? agentId = null, string? name = null)
    {
        if (status is not (TelemetryStatus.Succeeded or TelemetryStatus.Failed or TelemetryStatus.Cancelled))
            throw new ArgumentException("Expected a final status.", nameof(status));
        if (durationMs is { } duration && (!double.IsFinite(duration) || duration < 0))
            throw new ArgumentOutOfRangeException(nameof(durationMs));
        return Create(runId, operationId, type, status, parentId, agentId, name) with { DurationMs = durationMs };
    }

    private static TelemetryEvent Create(Guid runId, Guid operationId, TelemetryEventType type,
        TelemetryStatus status, Guid? parentId = null, Guid? agentId = null, string? name = null)
    {
        if (runId == Guid.Empty || operationId == Guid.Empty || parentId == Guid.Empty || agentId == Guid.Empty)
            throw new ArgumentException("IDs must not be empty.");
        return new TelemetryEvent
        {
            EventId = Guid.NewGuid(), RunId = runId, OperationId = operationId,
            ParentId = parentId, AgentId = agentId, Type = type, Status = status,
            Timestamp = DateTimeOffset.UtcNow, Name = name
        };
    }
}
