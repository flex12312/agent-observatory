using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using AgentObservatory.Contracts;
using AgentObservatory.Sdk;

var simulateOutage = args.Contains("--simulate-outage");
var address = args.FirstOrDefault(arg => !arg.StartsWith("--")) ?? "http://localhost:5080";
if (!Uri.TryCreate(address.TrimEnd('/') + "/", UriKind.Absolute, out var collector) ||
    collector.Scheme is not ("http" or "https") || !collector.IsLoopback ||
    collector.Query.Length != 0 || collector.Fragment.Length != 0 || collector.UserInfo.Length != 0)
{
    Console.Error.WriteLine("Specify a local Collector address, e.g. http://localhost:5080.");
    return 1;
}

using var api = new HttpClient { BaseAddress = collector, Timeout = TimeSpan.FromSeconds(5) };
using var delivery = new HttpClient(new DemoOutageHandler(simulateOutage));
var projectId = Guid.NewGuid();
var runId = Guid.NewGuid();
try
{
    using var project = await api.PostAsJsonAsync("api/projects", new { id = projectId, name = ".NET SDK demo" });
    project.EnsureSuccessStatusCode();
    using var run = await api.PostAsJsonAsync($"api/projects/{projectId}/runs", new { id = runId });
    run.EnsureSuccessStatusCode();
}
catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
{
    Console.Error.WriteLine("Start the local Collector and apply migrations before running the demo.");
    return 1;
}

Console.WriteLine($"Project: {projectId}");
Console.WriteLine($"Run:     {runId}");
await using var sdk = new AgentObservatoryClient(delivery, new ObservatoryOptions
{
    CollectorUri = collector,
    ProjectId = projectId,
    BatchSize = 3,
    FlushInterval = TimeSpan.FromMilliseconds(100)
});

var runTimer = Stopwatch.StartNew();
var agent = Guid.NewGuid();
var operation = Guid.NewGuid();
Track(TelemetryEvents.RunStarted(runId));
Track(TelemetryEvents.AgentStarted(runId, agent, runId, agent, "Demo worker"));
var agentTimer = Stopwatch.StartNew();
Track(TelemetryEvents.ToolCallStarted(runId, operation, agent, agent, "calculate"));

var timer = Stopwatch.StartNew();
await Task.Delay(150);
Track(TelemetryEvents.ToolCallFinished(runId, operation, agent, agent, TelemetryStatus.Failed, timer.Elapsed.TotalMilliseconds));
Track(TelemetryEvents.Error(runId, operation, "DemoFailure", agent, agent));

var retry = Guid.NewGuid();
Track(TelemetryEvents.Retry(runId, operation, 2, retry, agent, agent));
Track(TelemetryEvents.ToolCallStarted(runId, retry, agent, agent, "calculate"));
timer.Restart();
await Task.Delay(150);
Console.WriteLine("Application result: " + Enumerable.Range(1, 100).Sum());
Track(TelemetryEvents.ToolCallFinished(runId, retry, agent, agent, TelemetryStatus.Succeeded, timer.Elapsed.TotalMilliseconds));
Track(TelemetryEvents.AgentFinished(runId, agent, runId, agent, TelemetryStatus.Succeeded, agentTimer.Elapsed.TotalMilliseconds));
Track(TelemetryEvents.RunFinished(runId, TelemetryStatus.Succeeded, runTimer.Elapsed.TotalMilliseconds));

await sdk.StopAsync();
Console.WriteLine($"Delivery: {sdk.Statistics}");
try
{
    using var complete = await api.PostAsJsonAsync($"api/projects/{projectId}/runs/{runId}/complete",
        new { status = "succeeded" });
    complete.EnsureSuccessStatusCode();
}
catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
{
    Console.Error.WriteLine("Could not update the run status. The application work itself finished.");
}
return 0;

void Track(TelemetryEvent item)
{
    if (!sdk.TryTrack(item)) Console.WriteLine($"Event rejected: {item.Type}");
}

sealed class DemoOutageHandler(bool enabled) : DelegatingHandler(new HttpClientHandler())
{
    private int _attempts;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (enabled && Interlocked.Increment(ref _attempts) == 1)
        {
            Console.WriteLine("Simulated temporary Collector failure (503).");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
        return base.SendAsync(request, cancellationToken);
    }
}
