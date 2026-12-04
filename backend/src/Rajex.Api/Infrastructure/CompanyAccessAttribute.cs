using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Infrastructure;

/// <summary>
/// Resolves the caller's permissions in the company named by the {companyId} route value.
/// Users without access receive 404 so company identifiers cannot be probed.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class CompanyAccessAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var userId = http.User.UserId();
        if (userId is null) { context.Result = new UnauthorizedResult(); return; }
        if (!Guid.TryParse(context.RouteData.Values["companyId"]?.ToString(), out var companyId))
        {
            context.Result = new NotFoundResult(); return;
        }
        var perms = http.RequestServices.GetRequiredService<PermissionService>();
        var actor = await perms.ResolveAsync(userId.Value, companyId, http.RequestAborted);
        if (actor is null)
        {
            context.Result = new ObjectResult(new ProblemDetails { Status = 404, Title = "Company not found." }) { StatusCode = 404 };
            return;
        }
        http.Items[HttpContextExtensions.ActorKey] = actor;
        await next();
    }
}
