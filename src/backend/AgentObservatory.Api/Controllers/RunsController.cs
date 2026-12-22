using System.ComponentModel.DataAnnotations;
using AgentObservatory.Domain;
using AgentObservatory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgentObservatory.Api.Controllers;

[ApiController]
[Route("api/projects/{projectId:guid}/runs")]
public sealed class RunsController(ObservatoryDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(Guid projectId, CreateRunRequest request, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment()) return NotFound();
        if (request.Id == Guid.Empty)
            return BadRequest(new ProblemDetails { Title = "Run ID must not be empty", Status = 400 });
        if (!await db.Projects.AnyAsync(x => x.Id == projectId, cancellationToken))
            return NotFound();

        var run = new Run
        {
            ProjectId = projectId,
            Id = request.Id ?? Guid.NewGuid(),
            Status = RunStatus.Running,
            StartedAt = DateTimeOffset.UtcNow
        };

        db.Runs.Add(run);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "pk_runs" })
        {
            return Conflict(new ProblemDetails { Title = "Run already exists in this project", Status = 409 });
        }

        return CreatedAtAction(nameof(Get), new { projectId, runId = run.Id }, ToResponse(run));
    }

    [HttpGet]
    public async Task<IActionResult> List(Guid projectId,
        [FromQuery, Range(0, int.MaxValue)] int skip = 0,
        [FromQuery, Range(1, 100)] int limit = 50, CancellationToken cancellationToken = default)
    {
        if (!environment.IsDevelopment()) return NotFound();
        if (!await db.Projects.AnyAsync(x => x.Id == projectId, cancellationToken))
            return NotFound();

        var runs = await db.Runs.AsNoTracking().Where(x => x.ProjectId == projectId)
            .OrderByDescending(x => x.StartedAt).ThenBy(x => x.Id)
            .Skip(skip).Take(limit + 1).ToListAsync(cancellationToken);
        var hasMore = runs.Count > limit;
        if (hasMore) runs.RemoveAt(limit);
        return Ok(new { runs = runs.Select(ToResponse), hasMore });
    }

    [HttpGet("{runId:guid}")]
    public async Task<IActionResult> Get(Guid projectId, Guid runId, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment()) return NotFound();

        var run = await db.Runs.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == projectId && x.Id == runId, cancellationToken);
        return run is null ? NotFound() : Ok(ToResponse(run));
    }

    [HttpPost("{runId:guid}/complete")]
    public async Task<IActionResult> Complete(Guid projectId, Guid runId, CompleteRunRequest request,
        CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment()) return NotFound();

        var status = request.Status switch
        {
            "succeeded" => RunStatus.Succeeded,
            "failed" => RunStatus.Failed,
            "cancelled" => RunStatus.Cancelled,
            _ => (RunStatus?)null
        };
        if (status is null)
            return BadRequest(new ProblemDetails { Title = "Expected succeeded, failed or cancelled", Status = 400 });

        var query = db.Runs.Where(x => x.ProjectId == projectId && x.Id == runId);
        var run = await query.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (run is null) return NotFound();

        if (run.Status == RunStatus.Running)
        {
            var now = DateTimeOffset.UtcNow;
            var finishedAt = now >= run.StartedAt ? now : run.StartedAt;
            var finalStatus = status.Value;
            await query.Where(x => x.Status == RunStatus.Running)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(x => x.Status, finalStatus)
                    .SetProperty(x => x.FinishedAt, (DateTimeOffset?)finishedAt), cancellationToken);

            // Read the committed state, including a concurrent completion.
            run = await query.AsNoTracking().SingleAsync(cancellationToken);
        }

        return run.Status == status.Value
            ? Ok(ToResponse(run))
            : Conflict(new ProblemDetails { Title = "Run has already finished with another status", Status = 409 });
    }

    private static RunResponse ToResponse(Run run) =>
        new(run.Id, run.ProjectId, run.Status.ToString().ToLowerInvariant(), run.StartedAt, run.FinishedAt);
}

public sealed record CreateRunRequest(Guid? Id = null);
public sealed record CompleteRunRequest(string? Status);
public sealed record RunResponse(Guid Id, Guid ProjectId, string Status, DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt);
