using System.Net;

namespace AgentObservatory.Sdk.Tests;

internal sealed class StubHttpHandler(
    Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => send(request, cancellationToken);

    internal static HttpResponseMessage Reply(HttpStatusCode status = HttpStatusCode.OK) => new(status);
}
