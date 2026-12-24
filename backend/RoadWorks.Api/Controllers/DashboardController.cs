using Microsoft.AspNetCore.Mvc;
using RoadWorks.Api.Contracts;
using RoadWorks.Api.Middleware;
using RoadWorks.Api.Services;

namespace RoadWorks.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController(IDashboardService service) : ControllerBase
{
    [HttpGet("summary")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder, AppRoles.Viewer)]
    [EndpointSummary("Read non-sensitive operational totals for dashboard summary cards")]
    public async Task<ActionResult<DashboardSummaryResponse>> Summary(CancellationToken ct)
        => Ok(await service.Summary(ct));
}
