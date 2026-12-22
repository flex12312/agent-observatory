using AgentObservatory.Contracts;
using Xunit;

namespace AgentObservatory.Sdk.Tests;

public sealed class TelemetryEventsTests
{
    [Fact]
    public void StartAndFinishUseSameOperationButDistinctEventIds()
    {
        var run = Guid.NewGuid();
        var operation = Guid.NewGuid();
        var agent = Guid.NewGuid();
        var start = TelemetryEvents.ModelCallStarted(run, operation, run, agent);
        var finish = TelemetryEvents.ModelCallFinished(run, operation, run, agent,
            TelemetryStatus.Succeeded, 12.5, new ModelUsage { Model = "demo", InputTokens = 2 });
        Assert.NotEqual(start.EventId, finish.EventId);
        Assert.Equal(start.OperationId, finish.OperationId);
        Assert.Equal(start.ParentId, finish.ParentId);
        Assert.Equal(start.AgentId, finish.AgentId);
        Assert.Equal(TimeSpan.Zero, finish.Timestamp.Offset);
        Assert.Equal(TelemetryStatus.Running, start.Status);
        Assert.Equal(TelemetryEventType.ModelCallFinished, finish.Type);
        Assert.Equal(12.5, finish.DurationMs);
        Assert.Equal(2L, finish.Usage!.InputTokens);
    }

    [Fact]
    public void RunAndRetryFollowContract()
    {
        var run = Guid.NewGuid();
        var start = TelemetryEvents.RunStarted(run);
        Assert.Equal(run, start.OperationId);
        Assert.Null(start.ParentId);
        Assert.Null(start.AgentId);
        var next = Guid.NewGuid();
        var retry = TelemetryEvents.Retry(run, Guid.NewGuid(), 2, next);
        Assert.Equal(2, retry.Metadata!["attempt"].GetInt32());
        Assert.Equal(next, retry.Metadata["nextOperationId"].GetGuid());
        Assert.Equal(TelemetryStatus.Running, retry.Status);
    }

    [Fact]
    public void InvalidArgumentsAreRejected()
    {
        var run = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => TelemetryEvents.RunStarted(Guid.Empty));
        Assert.Throws<ArgumentException>(() => TelemetryEvents.RunFinished(run, TelemetryStatus.Running));
        Assert.Throws<ArgumentOutOfRangeException>(() => TelemetryEvents.RunFinished(run, TelemetryStatus.Succeeded, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => TelemetryEvents.Retry(run, Guid.NewGuid(), 1, Guid.NewGuid()));
    }
}
