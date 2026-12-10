using System.ComponentModel.DataAnnotations;
using AgentObservatory.Domain;
using AgentObservatory.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgentObservatory.Api.Controllers;

[ApiController]
[Route("api/projects")]
public sealed class ProjectsController(ObservatoryDbContext db, IWebHostEnvironment environment) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(CreateProjectRequest request, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment()) return NotFound();

        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200)
            return BadRequest(new ProblemDetails { Title = "Project name must contain 1 to 200 characters", Status = 400 });
        if (request.Id == Guid.Empty)
            return BadRequest(new ProblemDetails { Title = "Project ID must not be empty", Status = 400 });

        var project = new Project
        {
            Id = request.Id ?? Guid.NewGuid(),
            Name = name,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.Projects.Add(project);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "pk_projects" })
        {
            return Conflict(new ProblemDetails { Title = "Project already exists", Status = 409 });
        }

        return CreatedAtAction(nameof(Get), new { projectId = project.Id },
            new ProjectResponse(project.Id, project.Name, project.CreatedAt));
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery, Range(0, int.MaxValue)] int skip = 0,
        [FromQuery, Range(1, 100)] int limit = 50, CancellationToken cancellationToken = default)
    {
        if (!environment.IsDevelopment()) return NotFound();

        var projects = await db.Projects.AsNoTracking()
            .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip(skip).Take(limit + 1)
            .Select(x => new ProjectResponse(x.Id, x.Name, x.CreatedAt))
            .ToListAsync(cancellationToken);

        var hasMore = projects.Count > limit;
        if (hasMore) projects.RemoveAt(limit);
        return Ok(new { projects, hasMore });
    }

    [HttpGet("{projectId:guid}")]
    public async Task<IActionResult> Get(Guid projectId, CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment()) return NotFound();

        var project = await db.Projects.AsNoTracking()
            .Where(x => x.Id == projectId)
            .Select(x => new ProjectResponse(x.Id, x.Name, x.CreatedAt))
            .SingleOrDefaultAsync(cancellationToken);
        return project is null ? NotFound() : Ok(project);
    }
}

public sealed record CreateProjectRequest(string? Name, Guid? Id = null);
public sealed record ProjectResponse(Guid Id, string Name, DateTimeOffset CreatedAt);
