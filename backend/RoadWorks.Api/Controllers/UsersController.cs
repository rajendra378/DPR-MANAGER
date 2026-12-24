using Microsoft.AspNetCore.Mvc;
using RoadWorks.Api.Contracts;
using RoadWorks.Api.Middleware;
using RoadWorks.Api.Services;

namespace RoadWorks.Api.Controllers;

[ApiController]
[Route("api/users")]
[RequireRole(AppRoles.Admin)]
public sealed class UsersController(IUserManagementService service) : ControllerBase
{
    [HttpGet]
    [EndpointSummary("List authenticated users without password data")]
    public async Task<ActionResult<IReadOnlyList<UserResponse>>> List(CancellationToken ct)
        => Ok(await service.List(ct));

    [HttpPost]
    [EndpointSummary("Create an authenticated user")]
    public async Task<ActionResult<UserResponse>> Create(CreateUserRequest request, CancellationToken ct)
    {
        var result = await service.Create(request, ct);
        return CreatedAtAction(nameof(List), new { id = result.Id }, result);
    }

    [HttpPut("{id:long}/role")]
    [EndpointSummary("Change an authenticated user's role")]
    public async Task<ActionResult<UserResponse>> ChangeRole(long id, ChangeUserRoleRequest request, CancellationToken ct)
    {
        var result = await service.ChangeRole(id, request, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("{id:long}/status")]
    [EndpointSummary("Activate or deactivate an authenticated user")]
    public async Task<ActionResult<UserResponse>> ChangeStatus(long id, ChangeUserStatusRequest request, CancellationToken ct)
    {
        var result = await service.ChangeStatus(id, request, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("{id:long}/reset-password")]
    [EndpointSummary("Reset an authenticated user's password")]
    public async Task<IActionResult> ResetPassword(long id, ResetUserPasswordRequest request, CancellationToken ct)
        => await service.ResetPassword(id, request, ct) ? NoContent() : NotFound();
}
