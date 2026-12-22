namespace AgentObservatory.Sdk;

public sealed record ObservatoryOptions
{
    public required Uri CollectorUri { get; init; }
    public required Guid ProjectId { get; init; }
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public int QueueCapacity { get; init; } = 512;
    public int BatchSize { get; init; } = 50;
    public TimeSpan FlushInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(5);

    public int MaxAttempts { get; init; } = 3;
    public TimeSpan InitialRetryDelay { get; init; } = TimeSpan.FromMilliseconds(200);

    internal void Validate()
    {
        if (CollectorUri is null || !CollectorUri.IsAbsoluteUri ||
            CollectorUri.Scheme is not ("http" or "https") ||
            CollectorUri.Query.Length != 0 || CollectorUri.Fragment.Length != 0 ||
            CollectorUri.UserInfo.Length != 0)
            throw new ArgumentException("Expected an absolute HTTP(S) collector URL.", nameof(CollectorUri));
        if (ProjectId == Guid.Empty)
            throw new ArgumentException("Project ID must not be empty.", nameof(ProjectId));
        if (RequestTimeout <= TimeSpan.Zero || RequestTimeout > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(RequestTimeout));
        if (QueueCapacity is < 1 or > 10_000) throw new ArgumentOutOfRangeException(nameof(QueueCapacity));
        if (BatchSize is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(BatchSize));
        if (FlushInterval <= TimeSpan.Zero || FlushInterval > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(FlushInterval));
        if (ShutdownTimeout <= TimeSpan.Zero || ShutdownTimeout > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(ShutdownTimeout));
        if (MaxAttempts is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(MaxAttempts));
        if (InitialRetryDelay < TimeSpan.FromMilliseconds(1) || InitialRetryDelay > TimeSpan.FromSeconds(1))
            throw new ArgumentOutOfRangeException(nameof(InitialRetryDelay));
    }
}
