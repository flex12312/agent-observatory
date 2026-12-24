using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using AgentObservatory.Contracts;
using AgentObservatory.Sdk;

var simulateOutage = args.Contains("--simulate-outage");
var interactive = args.Contains("--interactive");
if (interactive && Console.IsInputRedirected)
{
    Console.Error.WriteLine("Interactive mode requires a terminal. Use --watch for a timed demonstration.");
    return 1;
}
var watch = args.Contains("--watch") || interactive;
var delay = watch ? 1500 : 150;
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
    using var project = await api.PostAsJsonAsync("api/projects", new { id = projectId, name = "Демонстрация SDK" });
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
if (collector.Port == 5080)
    Console.WriteLine($"Dashboard: http://127.0.0.1:5173/?project={projectId}&run={runId}");
await using var sdk = new AgentObservatoryClient(delivery, new ObservatoryOptions
{
    CollectorUri = collector,
    ProjectId = projectId,
    BatchSize = 3,
    FlushInterval = TimeSpan.FromMilliseconds(100),
    ShutdownTimeout = TimeSpan.FromSeconds(10)
});

var runTimer = Stopwatch.StartNew();
var coordinator = Guid.NewGuid();
Track(TelemetryEvents.RunStarted(runId));
Track(TelemetryEvents.AgentStarted(runId, coordinator, runId, coordinator, "Coordinator"));
var coordinatorTimer = Stopwatch.StartNew();

if (interactive)
{
    Console.WriteLine("Open the run in the dashboard, then press Enter to start the work.");
    Console.ReadLine();
}
else if (watch)
{
    Console.WriteLine("Open the project and active run in the dashboard. Work starts in 10 seconds.");
    await Task.Delay(TimeSpan.FromSeconds(10));
}

// A deterministic local planner stands in for a model. No external call or token count is invented.
var plan = Guid.NewGuid();
Track(TelemetryEvents.ModelCallStarted(runId, plan, coordinator, coordinator, "Plan work"));
var plannerTimer = Stopwatch.StartNew();
await Task.Delay(delay);
Track(TelemetryEvents.ModelCallFinished(runId, plan, coordinator, coordinator,
    TelemetryStatus.Succeeded, plannerTimer.Elapsed.TotalMilliseconds,
    new ModelUsage { Model = "local-demo-planner" }));

var results = await Task.WhenAll(CalculateAsync("First worker", 1, 50, retryOnce: true),
    CalculateAsync("Second worker", 51, 50, retryOnce: false));
Console.WriteLine("Application result: " + results.Sum());
Track(TelemetryEvents.AgentFinished(runId, coordinator, runId, coordinator,
    TelemetryStatus.Succeeded, coordinatorTimer.Elapsed.TotalMilliseconds));
Track(TelemetryEvents.RunFinished(runId, TelemetryStatus.Succeeded, runTimer.Elapsed.TotalMilliseconds));

async Task<int> CalculateAsync(string name, int first, int count, bool retryOnce)
{
    var worker = Guid.NewGuid();
    Track(TelemetryEvents.AgentStarted(runId, worker, coordinator, worker, name));
    var workerTimer = Stopwatch.StartNew();
    var operation = Guid.NewGuid();
    Track(TelemetryEvents.ToolCallStarted(runId, operation, worker, worker, "calculate"));
    var timer = Stopwatch.StartNew();
    int result;
    try
    {
        await Task.Delay(delay);
        if (retryOnce) throw new TimeoutException("Demonstration of a temporary operation failure.");
        result = Enumerable.Range(first, count).Sum();
        Track(TelemetryEvents.ToolCallFinished(runId, operation, worker, worker,
            TelemetryStatus.Succeeded, timer.Elapsed.TotalMilliseconds));
    }
    catch (TimeoutException)
    {
        Track(TelemetryEvents.Error(runId, operation, "demo-timeout", worker, worker));
        Track(TelemetryEvents.ToolCallFinished(runId, operation, worker, worker,
            TelemetryStatus.Failed, timer.Elapsed.TotalMilliseconds));
        var retry = Guid.NewGuid();
        Track(TelemetryEvents.Retry(runId, operation, 2, retry, worker, worker));
        Track(TelemetryEvents.ToolCallStarted(runId, retry, worker, worker, "calculate"));
        timer.Restart();
        await Task.Delay(delay);
        result = Enumerable.Range(first, count).Sum();
        Track(TelemetryEvents.ToolCallFinished(runId, retry, worker, worker,
            TelemetryStatus.Succeeded, timer.Elapsed.TotalMilliseconds));
    }
    Track(TelemetryEvents.AgentFinished(runId, worker, coordinator, worker,
        TelemetryStatus.Succeeded, workerTimer.Elapsed.TotalMilliseconds));
    return result;
}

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
    return 1;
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
