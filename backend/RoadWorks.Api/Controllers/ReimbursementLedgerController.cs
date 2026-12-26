using Microsoft.AspNetCore.Mvc;
using RoadWorks.Api.Contracts;
using RoadWorks.Api.Middleware;
using RoadWorks.Api.Services;

namespace RoadWorks.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class ReimbursementLedgerController(IReimbursementLedgerService service) : ControllerBase
{
    [HttpGet("reimbursement-parties/suggestions")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder, AppRoles.Viewer)]
    [EndpointSummary("Suggest employees and Vendor / Payee / Employee party names")]
    public async Task<ActionResult<IReadOnlyList<ReimbursementPartySuggestionResponse>>> PartySuggestions(string? query, CancellationToken ct)
        => Ok(await service.PartySuggestions(query, ct));

    [HttpGet("reimbursement-party-ledger")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder, AppRoles.Viewer)]
    [EndpointSummary("List spending-only entries for one generic reimbursement party")]
    public async Task<ActionResult<PartySpendingLedgerResponse>> PartyLedger(long? partyId, DateOnly? fromDate, DateOnly? toDate, long? projectId, CancellationToken ct)
        => Ok(await service.PartySpending(partyId, fromDate, toDate, projectId, ct));

    [HttpGet("reimbursement-ledger")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder, AppRoles.Viewer)]
    [EndpointSummary("List a cumulative employee reimbursement ledger with settlement totals")]
    public async Task<ActionResult<ReimbursementLedgerResponse>> List(DateOnly? fromDate, DateOnly? toDate, long? personId, long? projectId, CancellationToken ct)
        => Ok(await service.List(fromDate, toDate, personId, projectId, ct));

    [HttpPost("reimbursement-transfers")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [EndpointSummary("Record a company transfer linked to an employee")]
    public async Task<ActionResult<ReimbursementTransferResponse>> CreateTransfer(ReimbursementTransferRequest request, CancellationToken ct)
    {
        var actor = RequestIdentity.Get(HttpContext)?.Id ?? throw new ArgumentException("An authenticated user is required.");
        var result = await service.CreateTransfer(request, actor, ct);
        return Created($"/api/reimbursement-transfers/{result.Id}", result);
    }

    [HttpPut("expenses/{id:long}/reimbursement-attachment")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [RequestSizeLimit(10_500_000)]
    [EndpointSummary("Upload or replace an optional employee-expense reimbursement attachment")]
    public async Task<ActionResult<ReimbursementAttachmentResponse>> UploadExpenseAttachment(long id, IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { detail = "Select a reimbursement attachment." });
        await using var stream = file.OpenReadStream();
        await using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, ct);
        return Ok(await service.UploadExpenseAttachment(id, file.FileName, file.ContentType, memory.ToArray(), ct));
    }

    [HttpGet("expenses/{id:long}/reimbursement-attachment")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder, AppRoles.Viewer)]
    [EndpointSummary("View an authorized employee-expense reimbursement attachment")]
    public async Task<IActionResult> GetExpenseAttachment(long id, CancellationToken ct)
    {
        var attachment = await service.GetExpenseAttachment(id, ct);
        if (attachment is null) return NotFound();
        Response.Headers.ContentDisposition = $"inline; filename=\"{attachment.Value.FileName}\"";
        return File(attachment.Value.Data, attachment.Value.ContentType);
    }

    [HttpPut("reimbursement-transfers/{id:long}/attachment")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder)]
    [RequestSizeLimit(10_500_000)]
    [EndpointSummary("Upload or replace an optional company-transfer attachment")]
    public async Task<ActionResult<ReimbursementAttachmentResponse>> UploadTransferAttachment(long id, IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { detail = "Select a transfer attachment." });
        await using var stream = file.OpenReadStream();
        await using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, ct);
        return Ok(await service.UploadTransferAttachment(id, file.FileName, file.ContentType, memory.ToArray(), ct));
    }

    [HttpGet("reimbursement-transfers/{id:long}/attachment")]
    [RequireRole(AppRoles.Admin, AppRoles.Manager, AppRoles.Recorder, AppRoles.Viewer)]
    [EndpointSummary("View an authorized company-transfer attachment")]
    public async Task<IActionResult> GetTransferAttachment(long id, CancellationToken ct)
    {
        var attachment = await service.GetTransferAttachment(id, ct);
        if (attachment is null) return NotFound();
        Response.Headers.ContentDisposition = $"inline; filename=\"{attachment.Value.FileName}\"";
        return File(attachment.Value.Data, attachment.Value.ContentType);
    }
}
