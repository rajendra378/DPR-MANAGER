using Microsoft.AspNetCore.Mvc;
using RoadWorks.Api.Contracts;
using RoadWorks.Api.Middleware;
using RoadWorks.Api.Services;

namespace RoadWorks.Api.Controllers;

[ApiController]
[Route("api/labour-records")]
public sealed class LabourRecordsController(ILabourRecordsService service) : ControllerBase
{
    [HttpPost]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [EndpointSummary("Create a labour attendance and cost record")]
    public async Task<ActionResult<LabourRecordResponse>> Create(LabourRecordRequest request, CancellationToken ct)
    {
        var result = await service.Create(request, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Id }, result);
    }

    [HttpGet]
    [EndpointSummary("List labour records with date, project, person, category and payment-status filters")]
    public async Task<ActionResult<LabourRecordListResponse>> List(DateOnly? fromDate, DateOnly? toDate, long? projectId, long? personId, string? category, string? paymentStatus, CancellationToken ct)
        => Ok(await service.List(fromDate, toDate, projectId, personId, category, paymentStatus, ct));

    [HttpGet("{id:long}")]
    [EndpointSummary("Read one labour record")]
    public async Task<ActionResult<LabourRecordResponse>> Get(long id, CancellationToken ct)
    {
        var result = await service.Get(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("{id:long}")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [EndpointSummary("Edit one labour record")]
    public async Task<ActionResult<LabourRecordResponse>> Update(long id, LabourRecordRequest request, CancellationToken ct)
    {
        var result = await service.Update(id, request, ct);
        return result is null ? NotFound() : Ok(result);
    }
}
