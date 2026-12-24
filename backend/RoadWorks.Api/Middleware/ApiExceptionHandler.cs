using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace RoadWorks.Api.Middleware;

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context,Exception exception,CancellationToken ct)
    {
        var (status,detail)=exception switch
        {
            ArgumentException => (400,exception.Message),
            UnauthorizedAccessException => (401,"Invalid username/email or password."),
            InvalidOperationException => (409,exception.Message),
            PostgresException { SqlState: "23505" } => (409,"A record with these details already exists."),
            PostgresException { SqlState: "23503" or "23514" or "23502" or "22003" or "22001" } => (400,"The record contains an invalid reference or value. Refresh and check the entries."),
            _ => (500,"Unable to complete the request. Check the database connection and schema, then retry.")
        };
        logger.LogError(exception,"API request failed with status {Status}",status);
        context.Response.StatusCode=status;
        await context.Response.WriteAsJsonAsync(new ProblemDetails { Status=status,Title=status==500?"Server error":"Request could not be saved",Detail=detail },ct);
        return true;
    }
}
