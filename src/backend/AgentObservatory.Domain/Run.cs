namespace AgentObservatory.Domain;

public sealed class Run
{
    public Guid ProjectId { get; set; }
    public Guid Id { get; set; }
    public RunStatus Status { get; set; } = RunStatus.Running;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

public enum RunStatus
{
    Running,
    Succeeded,
    Failed,
    Cancelled
}
