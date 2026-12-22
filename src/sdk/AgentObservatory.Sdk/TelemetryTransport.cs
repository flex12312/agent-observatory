using System.Net;
using System.Net.Http.Headers;

namespace AgentObservatory.Sdk;

internal sealed class TelemetryTransport
{
    private readonly HttpClient _http;
    private readonly Uri _endpoint;
    private readonly TimeSpan _timeout;

    internal TelemetryTransport(HttpClient http, ObservatoryOptions options)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _http = http;
        _endpoint = new Uri(options.CollectorUri.AbsoluteUri.TrimEnd('/') + "/api/telemetry/events");
        _timeout = options.RequestTimeout;
    }

    internal async Task<DeliveryResponse> SendAsync(byte[] payload, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        using var content = new ByteArrayContent(payload);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint) { Content = content };
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        var retryAfter = response.Headers.RetryAfter;
        return new DeliveryResponse(response.StatusCode,
            retryAfter?.Delta ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : null));
    }
}

internal readonly record struct DeliveryResponse(HttpStatusCode StatusCode, TimeSpan? RetryAfter)
{
    internal bool IsSuccess => (int)StatusCode is >= 200 and < 300;
}
