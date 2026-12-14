using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using SmartSofto.Commerce.Application.Exceptions;
using SmartSofto.Commerce.Application.Interfaces;
using SmartSofto.Commerce.Infrastructure;
using SmartSofto.Commerce.Infrastructure.Services;

namespace SmartSofto.Commerce.Api.Services;

[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireFinancialOperationAttribute(bool staffOnly = false) : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (staffOnly && !context.HttpContext.User.IsInRole("Admin"))
        {
            await next();
            return;
        }

        var services = context.HttpContext.RequestServices;
        if (services.GetRequiredService<ICurrentTenantService>().TenantId is not int tenantId)
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        try
        {
            await FinancialWrite.ExecuteAsync(services.GetRequiredService<ApplicationDbContext>(), tenantId,
                context.HttpContext.Request.Headers["Idempotency-Key"].ToString(), () => next(),
                result => result.Exception == null && result.Result is IStatusCodeActionResult { StatusCode: >= 200 and < 300 });
        }
        catch (BusinessConflictException ex)
        {
            context.Result = new ConflictObjectResult(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            context.Result = new BadRequestObjectResult(ex.Message);
        }
    }
}
