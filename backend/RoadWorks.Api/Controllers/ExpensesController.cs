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
}
