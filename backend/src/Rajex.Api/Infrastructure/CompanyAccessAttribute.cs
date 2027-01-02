using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Localization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services;

namespace Rajex.Api.Infrastructure;

/// <summary>
/// Resolves the caller's permissions in the company named by the {companyId} route value.
/// Users without access receive 404 so company identifiers cannot be probed.
/// Runs before the automatic model-validation response (order -2000), so a caller without access gets 404, not a validation error.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class CompanyAccessAttribute : Attribute, IAsyncActionFilter, IOrderedFilter
{
    public int Order => -3000;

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
            context.Result = new ObjectResult(new ProblemDetails { Status = 404, Title = ServerText.ForReader("Company not found.") }) { StatusCode = 404 };
            return;
        }
        http.Items[HttpContextExtensions.ActorKey] = actor;
        CompanyClock.Use(await http.RequestServices.GetRequiredService<CompanyTimeZones>().GetAsync(companyId, http.RequestAborted));
        if (ReplyLanguage.Current.CompanyDecides)
            ReplyLanguage.Current.UseCompanyDefault(await http.RequestServices.GetRequiredService<CompanyLanguages>().GetAsync(companyId, http.RequestAborted));

        // Optional modules a company has switched off are refused here, for every caller, so hiding them in the menu is not the only control.
        var segments = http.Request.Path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];
        if (segments.Length > 4 && ModuleSwitches.ForPath(segments[4..]) is { } module)
        {
            var db = http.RequestServices.GetRequiredService<RajexDbContext>();
            var disabled = await db.Companies.AsNoTracking().Where(c => c.Id == companyId).Select(c => c.DisabledModules).FirstOrDefaultAsync(http.RequestAborted);
            if (ModuleSwitches.Parse(disabled).Contains(module.Code))
            {
                var problem = new ProblemDetails { Status = 403, Title = ServerText.ForReader($"The {module.Name} module is switched off for this company.") };
                problem.Extensions["code"] = "module.disabled";
                context.Result = new ObjectResult(problem) { StatusCode = 403 };
                return;
            }
        }
        await next();
    }
}
