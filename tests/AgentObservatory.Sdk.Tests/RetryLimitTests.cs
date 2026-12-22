using System.Net;
using System.Net.Http.Headers;
using Xunit;

namespace AgentObservatory.Sdk.Tests;

public sealed class RetryLimitTests
{
    [Fact]
    public async Task ExhaustedRetriesDoNotBlockNextBatch()
    {
        var attempts = 0;
        using var http = new HttpClient(new StubHttpHandler((_, _) =>
            Task.FromResult(StubHttpHandler.Reply(Interlocked.Increment(ref attempts) <= 3
                ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK))));
        await using var sdk = new AgentObservatoryClient(http, RetryTests.Options);
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        await sdk.StopAsync();
        Assert.Equal(4, attempts);
        Assert.Equal(new DeliveryStatistics(2, 1, 1, 0), sdk.Statistics);
    }

    [Fact]
    public async Task RetriesRateLimitButDoesNotWaitForLongRetryAfter()
    {
        var attempts = 0;
        using var http = new HttpClient(new StubHttpHandler((_, _) =>
        {
            var number = Interlocked.Increment(ref attempts);
            var response = StubHttpHandler.Reply(number == 2 ? HttpStatusCode.OK : HttpStatusCode.TooManyRequests);
            if (number != 2)
                response.Headers.RetryAfter = new RetryConditionHeaderValue(
                    number == 1 ? TimeSpan.Zero : TimeSpan.FromMinutes(1));
            return Task.FromResult(response);
        }));
        await using var sdk = new AgentObservatoryClient(http, RetryTests.Options);
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        await sdk.StopAsync();
        Assert.Equal(3, attempts);
        Assert.Equal(new DeliveryStatistics(2, 1, 1, 0), sdk.Statistics);
    }

    [Fact]
    public async Task ShutdownCancelsRetryDelay()
    {
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        using var http = new HttpClient(new StubHttpHandler((_, _) =>
        {
            Interlocked.Increment(ref attempts);
            var response = StubHttpHandler.Reply(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(4));
            sent.TrySetResult();
            return Task.FromResult(response);
        }));
        await using var sdk = new AgentObservatoryClient(http, RetryTests.Options with
        {
            ShutdownTimeout = TimeSpan.FromMilliseconds(50)
        });
        Assert.True(sdk.TryTrack(TelemetryEvents.RunStarted(Guid.NewGuid())));
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await sdk.StopAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, attempts);
        Assert.Equal(new DeliveryStatistics(1, 0, 1, 0), sdk.Statistics);
    }
}
