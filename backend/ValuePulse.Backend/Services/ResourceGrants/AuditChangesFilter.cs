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
            var id = new[] { "id", "key", "userId", "roleId", "teamKey" }.Select(k => route.TryGetValue(k, out var v) ? v?.ToString() : null).FirstOrDefault(v => !string.IsNullOrEmpty(v));
            // the resource's name, so the audit log reads "Finance analyst" rather than "role 24": set by the action
            // (deletes, where nothing is returned), or read from the returned object (creates get their new id there too)
            var items = context.HttpContext.Items;
            id ??= items.TryGetValue(AuditIdItem, out var iid) ? iid?.ToString() : null;
            var (rid, rname) = FromResult((executed.Result as ObjectResult)?.Value, id);
            id ??= rid;
            var resourceName = items.TryGetValue(AuditNameItem, out var nm) ? nm?.ToString() : rname;
            if (!string.IsNullOrWhiteSpace(resourceName)) args = new[] { new KeyValuePair<string, object?>(NameKey, resourceName) }.Concat(args).ToDictionary(a => a.Key, a => a.Value);
            id = string.IsNullOrEmpty(id) ? "-" : id;
            string detail;
            try { detail = JsonSerializer.Serialize(args, Compact); } catch { detail = string.Join(",", args.Keys); }
            if (detail.Length > 480) detail = detail[..480] + "…";
            await _audit.WriteAsync(_me.CompanyId, _area, id, _me.UserId, $"{_area.ToLowerInvariant()}.{name}", true, method.ToLowerInvariant(), detail: detail, collapse: false);
        }
        catch { /* auditing never fails the change it records */ }
    }

    /// <summary>HttpContext.Items keys an action can set to name what it changed (e.g. before deleting it).</summary>
    public const string AuditIdItem = "audit.id", AuditNameItem = "audit.name";
    /// <summary>The detail JSON's first key: the resource's name at the time (the audit log falls back to it).</summary>
    public const string NameKey = "_name";

    /// <summary>An (id, name) from a returned object: itself or one of its properties (e.g. RoleDetail.role), matching the route id when there is one.</summary>
    internal static (string? Id, string? Name) FromResult(object? value, string? wantId)
    {
        if (value == null) return (null, null);
        static (string? Id, string? Name) Pair(object o)
        {
            if (o is string || o is System.Collections.IEnumerable) return (null, null);
            var t = o.GetType();
            object? Get(params string[] names) => names.Select(n => t.GetProperty(n)).FirstOrDefault(p => p != null && p.GetIndexParameters().Length == 0)?.GetValue(o);
            var id = Get("Id", "id", "Key", "key")?.ToString();
            var name = Get("Name", "name", "Title", "title") as string;
            return (id, name);
        }
        try
        {
            var candidates = new List<object> { value };
            if (value is not string && value is not System.Collections.IEnumerable)
                candidates.AddRange(value.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0 && !p.PropertyType.IsPrimitive && p.PropertyType != typeof(string))
                    .Select(p => { try { return p.GetValue(value); } catch { return null; } }).Where(v => v != null)!);
            foreach (var c in candidates)
            {
                var (id, name) = Pair(c);
                if (id == null || string.IsNullOrWhiteSpace(name)) continue;
                if (wantId == null || id == wantId) return (id, name);
            }
        }
        catch { /* best effort */ }
        return (null, null);
    }
}
