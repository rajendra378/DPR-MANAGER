using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoadWorks.Api.Contracts;
using RoadWorks.Api.Services;

namespace RoadWorks.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(IAppAuthService service)
    : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("status")]
    [EndpointSummary("Read login and first-admin setup status without exposing credentials")]
    public async Task<ActionResult<AuthStatusResponse>> Status(CancellationToken ct)
        => Ok(await service.Status(HttpContext, ct));

    [AllowAnonymous]
    [HttpPost("bootstrap")]
    [EndpointSummary("Create the single first Admin using the server-side bootstrap secret")]
    public async Task<ActionResult<UserResponse>> Bootstrap(BootstrapAdminRequest request, CancellationToken ct)
        => Ok(await service.Bootstrap(request, ct));

    [AllowAnonymous]
    [HttpPost("login")]
    [EndpointSummary("Create a secure authenticated session")]
    public async Task<ActionResult<AuthSessionResponse>> Login(LoginRequest request, CancellationToken ct)
        => Ok(await service.Login(request, HttpContext, ct));

    [AllowAnonymous]
    [HttpGet("session")]
    [EndpointSummary("Read the current authenticated session")]
    public async Task<ActionResult<AuthSessionResponse>> Session(CancellationToken ct)
    {
        var user = await service.Authenticate(HttpContext, ct);
        if (user is null) return Unauthorized(new ProblemDetails { Status = 401, Title = "Authentication required", Detail = "Sign in to continue." });
        var expiresAt = HttpContext.Items[RequestIdentity.ExpiresItem] is DateTimeOffset expires ? expires : DateTimeOffset.UtcNow;
        return Ok(new AuthSessionResponse(user, expiresAt));
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    [EndpointSummary("Revoke the current authenticated session")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await service.Logout(HttpContext, ct);
        return NoContent();
    }
}
