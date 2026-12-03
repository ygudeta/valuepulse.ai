using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using ValuePulse.Backend.API.Services.Auth;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// Records every successful change (POST/PUT/PATCH/DELETE answering 2xx) on the controller it decorates in the audit
/// log: who, what (controller.action), on what (the route id), with the arguments in short. Used on the access,
/// roles, users, teams, governance, data-access and jobs controllers, so no administrative change goes unrecorded.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AuditChangesAttribute : TypeFilterAttribute
{
    public AuditChangesAttribute(string area) : base(typeof(AuditChangesFilter)) => Arguments = new object[] { area };
}

public sealed class AuditChangesFilter : IAsyncActionFilter
{
    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false, MaxDepth = 4 };
    private readonly string _area;
    private readonly AccessEventLog _audit;
    private readonly ICurrentUserContext _me;

    public AuditChangesFilter(string area, AccessEventLog audit, ICurrentUserContext me)
    {
        _area = area;
        _audit = audit;
        _me = me;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var method = context.HttpContext.Request.Method;
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method)) { await next(); return; }
        var args = context.ActionArguments.Where(a => a.Value is not CancellationToken).ToDictionary(a => a.Key, a => a.Value);
        var executed = await next();
        var status = executed.HttpContext.Response.StatusCode;
        if (executed.Result is IStatusCodeActionResult r && r.StatusCode != null) status = r.StatusCode.Value;
        if (executed.Exception != null && !executed.ExceptionHandled) status = 500;
        if (status is < 200 or >= 300) return;
        try
        {
            var name = (context.ActionDescriptor as ControllerActionDescriptor)?.ActionName ?? context.ActionDescriptor.DisplayName ?? "change";
            var route = context.RouteData.Values;
            var id = new[] { "id", "key", "userId", "roleId", "teamKey" }.Select(k => route.TryGetValue(k, out var v) ? v?.ToString() : null).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "-";
            string detail;
            try { detail = JsonSerializer.Serialize(args, Compact); } catch { detail = string.Join(",", args.Keys); }
            if (detail.Length > 480) detail = detail[..480] + "…";
            await _audit.WriteAsync(_me.CompanyId, _area, id, _me.UserId, $"{_area.ToLowerInvariant()}.{name}", true, method.ToLowerInvariant(), detail: detail, collapse: false);
        }
        catch { /* auditing never fails the change it records */ }
    }
}
