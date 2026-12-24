using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoadWorks.Api.Services;

namespace RoadWorks.Api.Middleware;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class RequireRoleAttribute(params string[] roles) : Attribute
{
    public IReadOnlySet<string> Roles { get; } = new HashSet<string>(roles.Select(role => role.ToUpperInvariant()), StringComparer.Ordinal);
}

public sealed class AuthMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IAppAuthService auth)
    {
        if (HttpMethods.IsOptions(context.Request.Method) || context.Request.Path.StartsWithSegments("/health") || context.Request.Path.StartsWithSegments("/openapi"))
        {
            await next(context);
            return;
        }

        var user = await auth.Authenticate(context, context.RequestAborted);
        var endpoint = context.GetEndpoint();
        var allowAnonymous = endpoint?.Metadata.GetMetadata<IAllowAnonymous>() is not null;
        var required = endpoint?.Metadata.GetMetadata<RequireRoleAttribute>();
        if (user is null && !allowAnonymous)
        {
            await WriteProblem(context, StatusCodes.Status401Unauthorized,
                context.Items.ContainsKey(RequestIdentity.ExpiredItem) ? "Session expired. Please sign in again." : "Authentication required. Sign in to continue.");
            return;
        }
        if (user is not null && required is not null && !required.Roles.Contains(user.Role))
        {
            await WriteProblem(context, StatusCodes.Status403Forbidden, "You do not have permission to perform this action.");
            return;
        }
        await next(context);
    }

    private static async Task WriteProblem(HttpContext context, int status, string detail)
    {
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = status,
            Title = status == StatusCodes.Status401Unauthorized ? "Authentication required" : "Access denied",
            Detail = detail
        });
    }
}
