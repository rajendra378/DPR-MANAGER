using Microsoft.AspNetCore.Mvc;
using RoadWorks.Api.Contracts;
using RoadWorks.Api.Services;

namespace RoadWorks.Api.Controllers;

[ApiController]
[Route("api/vehicle-records")]
public sealed class VehicleRecordsController(IVehicleRecordsService service) : ControllerBase
{
    [HttpPost]
    [EndpointSummary("Create a maintenance or rental-usage vehicle record")]
    public async Task<ActionResult<VehicleRecordResponse>> Create(VehicleRecordRequest request, CancellationToken ct)
    {
        var result = await service.Create(request, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Id }, result);
    }

    [HttpGet]
    [EndpointSummary("List vehicle records with machine, type, date and active-rental filters")]
    public async Task<ActionResult<VehicleRecordListResponse>> List(long? machineId, string? recordType, DateOnly? fromDate, DateOnly? toDate, bool? activeRental, CancellationToken ct)
        => Ok(await service.List(machineId, recordType, fromDate, toDate, activeRental, ct));

    [HttpGet("contracts")]
    [EndpointSummary("List existing hire contracts for a vehicle")]
    public async Task<ActionResult<IReadOnlyList<VehicleContractLookup>>> Contracts(long? machineId, CancellationToken ct)
        => Ok(await service.Contracts(machineId, ct));

    [HttpGet("{id:long}")]
    [EndpointSummary("Read one vehicle maintenance or rental-usage record")]
    public async Task<ActionResult<VehicleRecordResponse>> Get(long id, CancellationToken ct)
    {
        var result = await service.Get(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("{id:long}")]
    [EndpointSummary("Edit one vehicle maintenance or rental-usage record")]
    public async Task<ActionResult<VehicleRecordResponse>> Update(long id, VehicleRecordRequest request, CancellationToken ct)
    {
        var result = await service.Update(id, request, ct);
        return result is null ? NotFound() : Ok(result);
    }
}
