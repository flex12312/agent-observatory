using System.Net;
using System.Text;
using Xunit;

namespace AgentObservatory.Sdk.Tests;

public sealed class TelemetryTransportTests
{
    internal static ObservatoryOptions Options => new()
    {
        CollectorUri = new Uri("http://localhost:5080/"),
        ProjectId = Guid.NewGuid()
    };

    [Fact]
    public async Task SendsJsonToCollectorAndReturnsStatus()
    {
        using var client = new HttpClient(new StubHttpHandler(async (request, token) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("http://localhost:5080/api/telemetry/events", request.RequestUri!.AbsoluteUri);
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
            Assert.Equal("{}", await request.Content.ReadAsStringAsync(token));
            return StubHttpHandler.Reply(HttpStatusCode.BadRequest);
        }));
        var transport = new TelemetryTransport(client, Options);
        var result = await transport.SendAsync(Encoding.UTF8.GetBytes("{}"), CancellationToken.None);
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task CancelsSlowRequest()
    {
        using var client = new HttpClient(new StubHttpHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return StubHttpHandler.Reply();
        }));
        var transport = new TelemetryTransport(client, Options with { RequestTimeout = TimeSpan.FromMilliseconds(50) });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            transport.SendAsync([], CancellationToken.None));
    }

    [Fact]
    public void RejectsInvalidConfiguration()
    {
        using var client = new HttpClient();
        Assert.Throws<ArgumentException>(() => new TelemetryTransport(client, Options with { ProjectId = Guid.Empty }));
        Assert.Throws<ArgumentException>(() => new TelemetryTransport(client, Options with { CollectorUri = new Uri("relative", UriKind.Relative) }));
    }
}
