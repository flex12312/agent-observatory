using System.Collections.Concurrent;
using System.Net;
using Xunit;

namespace AgentObservatory.Sdk.Tests;

public sealed class RetryTests
{
    internal static ObservatoryOptions Options => TelemetryTransportTests.Options with
    {
        BatchSize = 1,
        InitialRetryDelay = TimeSpan.FromMilliseconds(1)
    };

    [Fact]
    public async Task RetriesTemporaryFailureWithIdenticalPayload()
    {
        var requests = new ConcurrentQueue<string>();
        var attempts = 0;
        using var http = new HttpClient(new StubHttpHandler(async (request, token) =>
        {
            requests.Enqueue(await request.Content!.ReadAsStringAsync(token));
            return StubHttpHandler.Reply(Interlocked.Increment(ref attempts) == 1
                ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK);
        }));
        await using var sdk = new AgentObservatoryClient(http, Options);
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        await sdk.StopAsync();
        Assert.Equal(2, attempts);
        Assert.Single(requests.Distinct());
        Assert.Equal(new DeliveryStatistics(1, 1, 0, 0), sdk.Statistics);
    }

    [Fact]
    public async Task RetriesNetworkErrorAndRequestTimeout()
    {
        var attempts = 0;
        using var http = new HttpClient(new StubHttpHandler(async (_, token) =>
        {
            switch (Interlocked.Increment(ref attempts))
            {
                case 1: throw new HttpRequestException("Temporary connection failure");
                case 2: await Task.Delay(Timeout.InfiniteTimeSpan, token); break;
            }
            return StubHttpHandler.Reply();
        }));
        await using var sdk = new AgentObservatoryClient(http,
            Options with { RequestTimeout = TimeSpan.FromMilliseconds(50) });
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        await sdk.StopAsync();
        Assert.Equal(3, attempts);
        Assert.Equal(new DeliveryStatistics(1, 1, 0, 0), sdk.Statistics);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    public async Task DoesNotRetryPermanentErrors(HttpStatusCode status)
    {
        var attempts = 0;
        using var http = new HttpClient(new StubHttpHandler((_, _) =>
        {
            Interlocked.Increment(ref attempts);
            return Task.FromResult(StubHttpHandler.Reply(status));
        }));
        await using var sdk = new AgentObservatoryClient(http, Options);
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        await sdk.StopAsync();
        Assert.Equal(1, attempts);
        Assert.Equal(new DeliveryStatistics(1, 0, 1, 0), sdk.Statistics);
    }
}
