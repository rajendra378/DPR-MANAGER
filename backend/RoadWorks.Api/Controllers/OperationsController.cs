using Microsoft.AspNetCore.Mvc;
using RoadWorks.Api.Contracts;
using RoadWorks.Api.Middleware;
using RoadWorks.Api.Services;

namespace RoadWorks.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class OperationsController(IOperationsService service, ISecurityAuditService audit) : ControllerBase
{
    [HttpGet("masters")]
    [EndpointSummary("List companies, vehicles and daily-entry selections")]
    public async Task<ActionResult<Masters>> Masters(CancellationToken ct) => Ok(await service.Masters(ct));

    [HttpPost("masters/{kind}")]
    [RequireRole(AppRoles.Admin)]
    [EndpointSummary("Register a company, vehicle, project or location")]
    public async Task<ActionResult<Lookup>> CreateMaster(string kind, MasterRequest request, CancellationToken ct)
    {
        var result=await service.CreateMaster(kind,request,ct);
        return Created("/api/masters",result);
    }
    [HttpGet("masters/companies")]
    [EndpointSummary("Load currently active registered companies")]
    public async Task<ActionResult<IReadOnlyList<Lookup>>> Companies(CancellationToken ct)
        => Ok(await service.ActiveCompanies(ct));
    [HttpGet("masters/machines")]
    [EndpointSummary("Load currently active registered vehicles")]
    public async Task<ActionResult<IReadOnlyList<Lookup>>> Machines(CancellationToken ct)
        => Ok(await service.ActiveMachines(ct));
    [HttpGet("masters/persons")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [EndpointSummary("Load currently active registered staff with optional identity details")]
    public async Task<ActionResult<IReadOnlyList<PersonLookup>>> Persons(CancellationToken ct)=>Ok(await service.ActivePersons(User.IsInRole(AppRoles.Admin), ct));
    [HttpGet("masters/projects")]
    public async Task<ActionResult<IReadOnlyList<Lookup>>> Projects(CancellationToken ct)=>Ok(await service.ActiveProjects(ct));
    [HttpGet("masters/locations")]
    public async Task<ActionResult<IReadOnlyList<Lookup>>> Locations(CancellationToken ct)=>Ok(await service.ActiveLocations(ct));
    [HttpPut("masters/companies/{id:long}")]
    [RequireRole(AppRoles.Admin)]
    [EndpointSummary("Edit a registered company name or ownership")]
    public async Task<ActionResult<Lookup>> UpdateCompany(long id, MasterRequest request, CancellationToken ct)
    {
        var result=await service.UpdateCompany(id,request,ct);
        return result is null ? NotFound() : Ok(result);
    }
    [HttpPut("masters/machines/{id:long}")]
    [RequireRole(AppRoles.Admin)]
    [EndpointSummary("Edit a registered vehicle name, owner, measurement or starting date")]
    public async Task<ActionResult<Lookup>> UpdateMachine(long id, MasterRequest request, CancellationToken ct)
    {
        var result=await service.UpdateMachine(id,request,ct);
        return result is null ? NotFound() : Ok(result);
    }
    [HttpPut("masters/persons/{id:long}")]
    [RequireRole(AppRoles.Admin)]
    public async Task<ActionResult<Lookup>> UpdatePerson(long id,MasterRequest request,CancellationToken ct){var result=await service.UpdatePerson(id,request,ct);return result is null?NotFound():Ok(result);}
    [HttpPut("masters/projects/{id:long}")]
    [RequireRole(AppRoles.Admin)]
    public async Task<ActionResult<Lookup>> UpdateProject(long id,MasterRequest request,CancellationToken ct){var result=await service.UpdateProject(id,request,ct);return result is null?NotFound():Ok(result);}
    [HttpPut("masters/locations/{id:long}")]
    [RequireRole(AppRoles.Admin)]
    public async Task<ActionResult<Lookup>> UpdateLocation(long id,MasterRequest request,CancellationToken ct){var result=await service.UpdateLocation(id,request,ct);return result is null?NotFound():Ok(result);}
    [HttpDelete("masters/companies/{id:long}")]
    [RequireRole(AppRoles.Admin)]
    [EndpointSummary("Deactivate a registered company while preserving historical records")]
    public async Task<ActionResult> DeleteCompany(long id, CancellationToken ct)
        => await service.DeactivateCompany(id,ct) ? NoContent() : NotFound();
    [HttpDelete("masters/machines/{id:long}")]
    [RequireRole(AppRoles.Admin)]
    [EndpointSummary("Deactivate a registered vehicle while preserving historical records")]
    public async Task<ActionResult> DeleteMachine(long id, CancellationToken ct)
        => await service.DeactivateMachine(id,ct) ? NoContent() : NotFound();
    [HttpDelete("masters/persons/{id:long}")]
    [RequireRole(AppRoles.Admin)]
    public async Task<ActionResult> DeletePerson(long id,CancellationToken ct)=>await service.DeactivatePerson(id,ct)?NoContent():NotFound();
    [HttpPut("masters/persons/{id:long}/documents/{documentType}")]
    [RequireRole(AppRoles.Admin)]
    [RequestSizeLimit(10_500_000)]
    [EndpointSummary("Upload or replace an optional staff Aadhaar, bank or PAN image")]
    public async Task<ActionResult<PersonDocumentResponse>> SavePersonDocument(long id, string documentType, IFormFile image, CancellationToken ct)
    {
        if (image is null || image.Length == 0) return BadRequest(new { detail = "Select an image file." });
        await using var stream = image.OpenReadStream();
        await using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, ct);
        var result = await service.SavePersonDocument(id, documentType, image.FileName, image.ContentType, memory.ToArray(), ct);
        await audit.Write(RequestIdentity.Get(HttpContext)?.Id, "SENSITIVE_STAFF_DOCUMENT_ACCESS", id, ct);
        return Ok(result);
    }
    [HttpGet("masters/persons/{id:long}/documents/{documentType}")]
    [RequireRole(AppRoles.Admin)]
    [EndpointSummary("Download a staff Aadhaar, bank or PAN image")]
    public async Task<IActionResult> GetPersonDocument(long id, string documentType, CancellationToken ct)
    {
        var image = await service.GetPersonDocument(id, documentType, ct);
        await audit.Write(RequestIdentity.Get(HttpContext)?.Id, "SENSITIVE_STAFF_DOCUMENT_ACCESS", id, ct);
        return image is null ? NotFound() : File(image.Value.Data, image.Value.ContentType, image.Value.FileName);
    }
    [HttpDelete("masters/projects/{id:long}")]
    [RequireRole(AppRoles.Admin)]
    public async Task<ActionResult> DeleteProject(long id,CancellationToken ct)=>await service.DeactivateProject(id,ct)?NoContent():NotFound();
    [HttpDelete("masters/locations/{id:long}")]
    [RequireRole(AppRoles.Admin)]
    public async Task<ActionResult> DeleteLocation(long id,CancellationToken ct)=>await service.DeactivateLocation(id,ct)?NoContent():NotFound();
    [HttpGet("dpr")]
    [EndpointSummary("Load a project's daily DPR")]
    public async Task<ActionResult<DprResponse>> GetDpr(long projectId, DateOnly date, CancellationToken ct)
    {
        var report=await service.GetDpr(projectId,date,ct);
        return report is null ? NotFound() : Ok(report);
    }
    [HttpGet("dpr/records")]
    [EndpointSummary("Browse saved DPRs, optionally filtered by exact date and project")]
    public async Task<ActionResult<StoredDprPage>> StoredDprs(CancellationToken ct, DateOnly? date=null, long? projectId=null, int page=1, int pageSize=25)
        => Ok(await service.StoredDprs(date,projectId,page,pageSize,ct));

    [HttpGet("dpr/records/{id:long}")]
    [EndpointSummary("Read saved DPR details with historical vehicle ownership and master labels")]
    public async Task<ActionResult<StoredDprDetail>> StoredDpr(long id,CancellationToken ct)
    {
        var result=await service.StoredDpr(id,ct);
        return result is null ? NotFound() : Ok(result);
    }
    [HttpGet("dpr/vehicle-history")]
    [EndpointSummary("Read a vehicle's saved DPR work entries for an inclusive date range and optional shift")]
    public async Task<ActionResult<VehicleDprHistoryResponse>> VehicleDprHistory(long machineId, DateOnly fromDate, DateOnly toDate, string? shift, CancellationToken ct)
    {
        var result=await service.VehicleDprHistory(machineId,fromDate,toDate,shift,ct);
        return result is null ? NotFound() : Ok(result);
    }
    [HttpDelete("dpr/records/{id:long}")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager)]
    [EndpointSummary("Delete a draft DPR while protecting submitted and approved reports")]
    public async Task<ActionResult> DeleteStoredDpr(long id,CancellationToken ct)
        => await service.DeleteDpr(id,ct) ? NoContent() : NotFound();
    [HttpPost("dpr/{id:long}/images")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [RequestSizeLimit(10_500_000)]
    [EndpointSummary("Attach an image to a draft DPR")]
    public async Task<ActionResult<DprImageResponse>> AddDprImage(long id, IFormFile image, CancellationToken ct)
    {
        if(image is null || image.Length==0) return BadRequest(new { detail="Select an image file." });
        await using var stream=image.OpenReadStream();
        await using var memory=new MemoryStream();
        await stream.CopyToAsync(memory,ct);
        var result=await service.AddDprImage(id,image.FileName,image.ContentType,memory.ToArray(),ct);
        return Created($"/api/dpr/images/{result.Id}",result);
    }
    [HttpGet("dpr/images/{imageId:long}")]
    [EndpointSummary("Download a DPR image attachment")]
    public async Task<IActionResult> GetDprImage(long imageId,CancellationToken ct)
    {
        var image=await service.GetDprImage(imageId,ct);
        return image is null ? NotFound() : File(image.Value.Data,image.Value.ContentType,image.Value.FileName);
    }
    [HttpPut("dpr")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [EndpointSummary("Save a complete draft DPR, including own and external vehicles")]
    public async Task<ActionResult<DprResponse>> SaveDpr(SaveDprRequest request,CancellationToken ct) => Ok(await service.SaveDpr(request,ct));

    [HttpGet("diesel")]
    [EndpointSummary("Read daily diesel issues and persisted total with shift breakdown")]
    public async Task<ActionResult<DieselDayResponse>> Diesel(DateOnly date,CancellationToken ct) => Ok(await service.DieselDay(date,ct));

    [HttpGet("diesel/range")]
    [EndpointSummary("Read diesel inventory and issue totals for one day or an inclusive date range")]
    public async Task<ActionResult<DieselRangeResponse>> DieselRange(DateOnly fromDate, DateOnly toDate, CancellationToken ct)
        => Ok(await service.DieselRange(fromDate, toDate, ct));

    [HttpGet("diesel/vehicle-range")]
    [EndpointSummary("Read one vehicle's diesel totals for an inclusive date range")]
    public async Task<ActionResult<DieselVehicleRangeResponse>> DieselVehicleRange(long machineId, DateOnly fromDate, DateOnly toDate, CancellationToken ct)
    {
        var result=await service.DieselVehicleRange(machineId,fromDate,toDate,ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("diesel")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [EndpointSummary("Record diesel issued to a vehicle in a morning or night shift")]
    public async Task<ActionResult<DieselResponse>> Issue(DieselRequest request,CancellationToken ct)
    {
        var result=await service.IssueDiesel(request,ct);
        return Created($"/api/diesel?date={result.IssueDate:yyyy-MM-dd}",result);
    }
    [HttpGet("diesel/stock")]
    [EndpointSummary("Read available diesel stock")]
    public async Task<ActionResult<StockResponse>> Stock(CancellationToken ct) => Ok(await service.Stock(ct));

    [HttpPost("diesel/restocks")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [EndpointSummary("Record a diesel delivery")]
    public async Task<ActionResult> Restock(RestockRequest request,CancellationToken ct)
    {
        var id=await service.Restock(request,ct);
        return Created("/api/diesel/stock",new { id });
    }
}
