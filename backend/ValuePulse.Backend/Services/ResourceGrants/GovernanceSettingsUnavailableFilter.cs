using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// A governance save was refused because the company's current settings could not be read (nothing was written):
/// answer 503 so the person can try again, instead of a 500.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class GovernanceSettingsUnavailableFilterAttribute : ExceptionFilterAttribute
{
    public override void OnException(ExceptionContext context)
    {
        if (context.Exception is not GovernanceSettingsUnavailableException) return;
        context.Result = new ObjectResult(new { message = "The governance settings can't be reached right now. Nothing was changed; please try again." }) { StatusCode = 503 };
        context.ExceptionHandled = true;
    }
}
