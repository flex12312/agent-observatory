using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using AgentObservatory.Contracts;
using Xunit;

namespace AgentObservatory.Sdk.Tests;

public sealed class AgentObservatoryClientTests
{
    [Fact]
    public async Task SendsFullAndPartialBatchesWithOriginalIds()
    {
        var bodies = new ConcurrentQueue<string>();
        using var http = new HttpClient(new StubHttpHandler(async (request, token) =>
        {
            bodies.Enqueue(await request.Content!.ReadAsStringAsync(token));
            return StubHttpHandler.Reply();
        }));
        var options = TelemetryTransportTests.Options with { BatchSize = 2 };
        await using var sdk = new AgentObservatoryClient(http, options);
        var run = Guid.NewGuid();
        var events = new[] { TelemetryEvents.RunStarted(run),
            TelemetryEvents.Error(run, run, "Demo"), TelemetryEvents.RunFinished(run, TelemetryStatus.Succeeded) };
        foreach (var item in events) Assert.True(sdk.TryTrack(item));
        await sdk.StopAsync();

        var ids = new List<Guid>();
        var sizes = new List<int>();
        foreach (var body in bodies)
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
            Assert.Equal(options.ProjectId, root.GetProperty("projectId").GetGuid());
            var items = root.GetProperty("events");
            sizes.Add(items.GetArrayLength());
            ids.AddRange(items.EnumerateArray().Select(e => e.GetProperty("eventId").GetGuid()));
        }
        Assert.Equal(new[] { 2, 1 }, sizes);
        Assert.Equal(events.Select(e => e.EventId), ids);
        Assert.Equal(new DeliveryStatistics(3, 3, 0, 0), sdk.Statistics);
    }

    [Fact]
    public async Task FlushesPartialBatchWithoutStop()
    {
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new StubHttpHandler((_, _) =>
        {
            delivered.TrySetResult();
            return Task.FromResult(StubHttpHandler.Reply());
        }));
        await using var sdk = new AgentObservatoryClient(http,
            TelemetryTransportTests.Options with { FlushInterval = TimeSpan.FromMilliseconds(20) });
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        await delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await sdk.StopAsync();
        Assert.Equal(1, sdk.Statistics.Delivered);
    }

    [Fact]
    public async Task PermanentFailureDoesNotStopExporter()
    {
        var count = 0;
        using var http = new HttpClient(new StubHttpHandler((_, _) =>
            Task.FromResult(StubHttpHandler.Reply(Interlocked.Increment(ref count) == 1
                ? HttpStatusCode.BadRequest : HttpStatusCode.OK))));
        await using var sdk = new AgentObservatoryClient(http, TelemetryTransportTests.Options with { BatchSize = 1 });
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        await sdk.StopAsync();
        Assert.Equal(new DeliveryStatistics(2, 1, 1, 0), sdk.Statistics);
    }
}
