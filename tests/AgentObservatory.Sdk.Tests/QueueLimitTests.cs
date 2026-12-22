using System.Text.Json;
using AgentObservatory.Contracts;
using Xunit;

namespace AgentObservatory.Sdk.Tests;

public sealed class QueueLimitTests
{
    [Fact]
    public async Task FullQueueRejectsNewEventsWithoutWaitingForServer()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new StubHttpHandler(async (_, token) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            return StubHttpHandler.Reply();
        }));
        await using var sdk = new AgentObservatoryClient(http,
            TelemetryTransportTests.Options with { QueueCapacity = 1, BatchSize = 1 });
        var run = Guid.NewGuid();
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(run)));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.True(sdk.TryTrack(TelemetryEvents.Error(run, run, "Demo")));
            Assert.False(sdk.TryTrack(TelemetryEvents.RunFinished(run, TelemetryStatus.Succeeded)));
        }
        finally { release.TrySetResult(); }
        await sdk.StopAsync();
        Assert.Equal(new DeliveryStatistics(2, 2, 0, 1), sdk.Statistics);
        Assert.False(sdk.TryTrack(TelemetryEvents.RunStarted(run)));
        Assert.Equal(2, sdk.Statistics.Rejected);
    }

    [Fact]
    public async Task ShutdownCancelsPendingRequestAndCountsUnconfirmedEvents()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new StubHttpHandler(async (_, token) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return StubHttpHandler.Reply();
        }));
        await using var sdk = new AgentObservatoryClient(http, TelemetryTransportTests.Options with
        {
            BatchSize = 1, ShutdownTimeout = TimeSpan.FromMilliseconds(50)
        });
        var run = Guid.NewGuid();
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(run)));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(sdk.TryTrack(TelemetryEvents.RunFinished(run, TelemetryStatus.Succeeded)));
        var stop = sdk.StopAsync();
        Assert.Same(stop, sdk.StopAsync());
        await stop.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new DeliveryStatistics(2, 0, 2, 0), sdk.Statistics);
    }

    [Fact]
    public async Task RejectsOversizeEventAndTakesSnapshotOfMetadata()
    {
        var body = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new StubHttpHandler(async (request, token) =>
        {
            body.TrySetResult(await request.Content!.ReadAsStringAsync(token));
            return StubHttpHandler.Reply();
        }));
        await using var sdk = new AgentObservatoryClient(http, TelemetryTransportTests.Options);
        var run = Guid.NewGuid();
        Assert.False(sdk.TryTrack(TelemetryEvents.RunStarted(run) with { Name = new string('x', 8192) }));
        var metadata = new Dictionary<string, JsonElement> { ["value"] = JsonSerializer.SerializeToElement("before") };
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(run) with { Metadata = metadata }));
        metadata["value"] = JsonSerializer.SerializeToElement("after");
        await sdk.StopAsync();
        using var json = JsonDocument.Parse(await body.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("before", json.RootElement.GetProperty("events")[0].GetProperty("metadata").GetProperty("value").GetString());
        Assert.Equal(new DeliveryStatistics(1, 1, 0, 1), sdk.Statistics);
    }
}
