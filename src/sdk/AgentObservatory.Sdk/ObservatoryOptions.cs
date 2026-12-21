namespace AgentObservatory.Sdk;

public sealed record ObservatoryOptions
{
    public required Uri CollectorUri { get; init; }
    public required Guid ProjectId { get; init; }
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(5);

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
    }
}
