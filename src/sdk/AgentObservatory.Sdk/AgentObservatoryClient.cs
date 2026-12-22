using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using AgentObservatory.Contracts;

namespace AgentObservatory.Sdk;

public sealed class AgentObservatoryClient : IAsyncDisposable
{
    // 100 events of this size plus the batch envelope stay below the Collector's 1 MiB limit.
    public const int MaxEventBytes = 8 * 1024;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ObservatoryOptions _options;
    private readonly TelemetryTransport _transport;
    private readonly Channel<byte[]> _queue;
    private readonly CancellationTokenSource _abort = new();
    private readonly Task _worker;
    private readonly object _stopLock = new();
    private Task? _stopTask;
    private long _queued, _delivered, _dropped, _rejected;

    public AgentObservatoryClient(HttpClient httpClient, ObservatoryOptions options)
    {
        _transport = new TelemetryTransport(httpClient, options);
        _options = options;
        _queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(options.QueueCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });
        _worker = Task.Run(ExportAsync);
    }

    // True means accepted into memory, not persisted on the server.
    public bool TryTrack(TelemetryEvent item)
    {
        if (item is null || item.EventId == Guid.Empty || item.RunId == Guid.Empty ||
            item.OperationId == Guid.Empty || item.Timestamp == default || item.Timestamp.Offset != TimeSpan.Zero)
            return Reject();

        byte[] payload;
        try
        {
            payload = JsonSerializer.SerializeToUtf8Bytes(item, JsonOptions);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return Reject();
        }

        if (payload.Length > MaxEventBytes || !_queue.Writer.TryWrite(payload)) return Reject();
        Interlocked.Increment(ref _queued);
        return true;
    }

    public DeliveryStatistics Statistics => new(
        Interlocked.Read(ref _queued), Interlocked.Read(ref _delivered),
        Interlocked.Read(ref _dropped), Interlocked.Read(ref _rejected));

    public Task StopAsync()
    {
        lock (_stopLock)
        {
            if (_stopTask is not null) return _stopTask;
            _queue.Writer.TryComplete();
            _abort.CancelAfter(_options.ShutdownTimeout);
            return _stopTask = WaitForWorkerAsync();
        }
    }

    public ValueTask DisposeAsync() => new(StopAsync());

    private bool Reject()
    {
        Interlocked.Increment(ref _rejected);
        return false;
    }

    private async Task WaitForWorkerAsync()
    {
        try { await _worker.ConfigureAwait(false); }
        finally { _abort.Dispose(); }
    }

    private async Task ExportAsync()
    {
        var batch = new List<byte[]>(_options.BatchSize);
        var token = _abort.Token;
        try
        {
            while (await _queue.Reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                if (!_queue.Reader.TryRead(out var first)) continue;
                batch.Add(first);
                var started = Stopwatch.GetTimestamp();

                while (batch.Count < _options.BatchSize)
                {
                    token.ThrowIfCancellationRequested();
                    var remaining = _options.FlushInterval - Stopwatch.GetElapsedTime(started);
                    if (remaining <= TimeSpan.Zero) break;
                    if (_queue.Reader.TryRead(out var item))
                    {
                        batch.Add(item);
                        continue;
                    }
                    using var flush = CancellationTokenSource.CreateLinkedTokenSource(token);
                    flush.CancelAfter(remaining);
                    try
                    {
                        if (!await _queue.Reader.WaitToReadAsync(flush.Token).ConfigureAwait(false)) break;
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested)
                    {
                        break;
                    }
                }

                bool delivered = await DeliverAsync(EncodeBatch(batch), token).ConfigureAwait(false);
                if (delivered) Interlocked.Add(ref _delivered, batch.Count);
                else Interlocked.Add(ref _dropped, batch.Count);
                batch.Clear();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Shutdown deadline expired; remaining events cannot be confirmed.
        }
        finally
        {
            _queue.Writer.TryComplete();
            Interlocked.Add(ref _dropped, batch.Count);
            while (_queue.Reader.TryRead(out _)) Interlocked.Increment(ref _dropped);
        }
    }

    private byte[] EncodeBatch(List<byte[]> batch)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", TelemetryBatch.CurrentSchemaVersion);
            writer.WriteString("projectId", _options.ProjectId);
            writer.WriteStartArray("events");
            foreach (var item in batch) writer.WriteRawValue(item, skipInputValidation: true);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return buffer.ToArray();
    }

    private async Task<bool> DeliverAsync(byte[] payload, CancellationToken token)
    {
        for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            TimeSpan? retryAfter = null;
            try
            {
                var response = await _transport.SendAsync(payload, token).ConfigureAwait(false);
                if (response.IsSuccess) return true;
                if (!IsTransient(response.StatusCode)) return false;
                retryAfter = response.RetryAfter;
            }
            catch (HttpRequestException exception)
            {
                if (exception.StatusCode is { } status && !IsTransient(status)) return false;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            catch (ObjectDisposedException) { return false; }

            if (attempt == _options.MaxAttempts) return false;
            // Do not retry sooner than requested by the server, or wait indefinitely.
            if (retryAfter is { } requested && requested > MaxRetryDelay) return false;
            var delay = TimeSpan.FromMilliseconds(Math.Min(MaxRetryDelay.TotalMilliseconds,
                _options.InitialRetryDelay.TotalMilliseconds * Math.Pow(2, attempt - 1)));
            if (retryAfter is { } minimum && minimum > delay) delay = minimum;
            await Task.Delay(delay, token).ConfigureAwait(false);
        }
        return false;
    }
    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
            || (int)status is >= 500 and <= 599;
}

public readonly record struct DeliveryStatistics(long Queued, long Delivered, long Dropped, long Rejected);
