using Microsoft.AspNetCore.Mvc;
using RoadWorks.Api.Contracts;
using RoadWorks.Api.Services;

namespace RoadWorks.Api.Controllers;

[ApiController]
[Route("api/reports")]
public sealed class ReportsController(IReportsService service) : ControllerBase
{
    [HttpPost("generate")]
    [EndpointSummary("Generate an approved read-only report from a natural-language prompt")]
    public async Task<ActionResult<ReportResponse>> Generate(ReportRequest request, CancellationToken ct)
        => Ok(await service.Generate(request, ct));
}
