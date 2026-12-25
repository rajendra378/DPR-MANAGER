using Microsoft.AspNetCore.Mvc;
using RoadWorks.Api.Contracts;
using RoadWorks.Api.Middleware;
using RoadWorks.Api.Services;

namespace RoadWorks.Api.Controllers;

[ApiController]
[Route("api/expenses")]
public sealed class ExpensesController(IExpensesService service) : ControllerBase
{
    [HttpPost]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [EndpointSummary("Create a project or general expense")]
    public async Task<ActionResult<ExpenseResponse>> Create(ExpenseRequest request, CancellationToken ct)
    {
        var result = await service.Create(request, ct);
        return CreatedAtAction(nameof(Get), new { id = result.Id }, result);
    }

    [HttpGet]
    [EndpointSummary("List expenses with optional date, project, category and vendor/payee filters")]
    public async Task<ActionResult<ExpenseListResponse>> List(DateOnly? fromDate, DateOnly? toDate, long? projectId, string? category, string? vendorOrPayee, CancellationToken ct)
        => Ok(await service.List(fromDate, toDate, projectId, category, vendorOrPayee, ct));

    [HttpGet("{id:long}")]
    [EndpointSummary("Read one expense")]
    public async Task<ActionResult<ExpenseResponse>> Get(long id, CancellationToken ct)
    {
        var result = await service.Get(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("{id:long}")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [EndpointSummary("Edit one expense")]
    public async Task<ActionResult<ExpenseResponse>> Update(long id, ExpenseRequest request, CancellationToken ct)
    {
        var result = await service.Update(id, request, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPut("{id:long}/receipt")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [RequestSizeLimit(10_500_000)]
    [EndpointSummary("Upload or replace an optional expense receipt image or PDF")]
    public async Task<ActionResult<ExpenseReceiptResponse>> UploadReceipt(long id, IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { detail = "Select a receipt image or PDF file." });

        await using var stream = file.OpenReadStream();
        await using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, ct);
        var result = await service.UploadReceipt(id, file.FileName, file.ContentType, memory.ToArray(), ct);
        return Ok(result);
    }

    [HttpGet("{id:long}/receipt")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder, AppRoles.Viewer)]
    [EndpointSummary("View an authorized expense receipt image or PDF")]
    public async Task<IActionResult> GetReceipt(long id, CancellationToken ct)
    {
        var receipt = await service.GetReceipt(id, ct);
        if (receipt is null) return NotFound();
        Response.Headers.ContentDisposition = $"inline; filename=\"{receipt.Value.FileName}\"";
        return File(receipt.Value.Data, receipt.Value.ContentType);
    }
}
