using System.ComponentModel.DataAnnotations;
using AgentObservatory.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AgentObservatory.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(UserManager<ObservatoryUser> users,
    SignInManager<ObservatoryUser> signInManager, IWebHostEnvironment environment) : ControllerBase
{
    [HttpPost("register")]
    [EnableRateLimiting("auth")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> Register(UserCredentials request)
    {
        if (!environment.IsDevelopment()) return NotFound();
        var user = new ObservatoryUser { Id = Guid.NewGuid(), UserName = request.UserName };
        try
        {
            var result = await users.CreateAsync(user, request.Password);
            if (!result.Succeeded)
            {
                if (result.Errors.Any(e => e.Code == "DuplicateUserName")) return DuplicateUserName();
                return ValidationProblem(new ValidationProblemDetails(
                    new Dictionary<string, string[]> { ["credentials"] = result.Errors.Select(e => e.Description).ToArray() }));
            }
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "UserNameIndex" })
        {
            return DuplicateUserName();
        }
        return StatusCode(StatusCodes.Status201Created, new UserResponse(user.Id, user.UserName!));
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> Login(UserCredentials request)
    {
        if (!environment.IsDevelopment()) return NotFound();
        var user = await users.FindByNameAsync(request.UserName);
        if (user is null) return Unauthorized();
        var result = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded) return Unauthorized();

        Response.Headers.CacheControl = "no-store";
        var principal = await signInManager.CreateUserPrincipalAsync(user);
        return SignIn(principal, IdentityConstants.BearerScheme);
    }

    [Authorize(AuthenticationSchemes = IdentityConstants.BearerScheme)]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        if (!environment.IsDevelopment()) return NotFound();
        var user = await users.GetUserAsync(User);
        return user is null ? Unauthorized() : Ok(new UserResponse(user.Id, user.UserName!));
    }

    private ObjectResult DuplicateUserName() => Conflict(new ProblemDetails
    {
        Title = "User name is already in use.", Status = 409
    });
}

public sealed class UserCredentials
{
    [Required, StringLength(64, MinimumLength = 3)]
    public string UserName { get; init; } = string.Empty;

    [Required, StringLength(128)]
    public string Password { get; init; } = string.Empty;
}

public sealed record UserResponse(Guid Id, string UserName);
