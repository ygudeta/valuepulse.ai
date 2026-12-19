using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>Who an actor is in the audit log. Decided by the server from the account, when the event is written.</summary>
public static class AuditActors
{
    public const string Agent = "agent", Integration = "integration", Person = "user";
    public const string AgentSuffix = "(AI agent)";
    /// <summary>What integrations (agents included) were recorded as before agents had their own actor kind.</summary>
    public const string Legacy = "service";

    public static string FromAccount(string? accountKind, string? name) =>
        !string.Equals(accountKind, "service", StringComparison.OrdinalIgnoreCase) ? Person
        : name?.TrimEnd().EndsWith(AgentSuffix, StringComparison.OrdinalIgnoreCase) == true ? Agent : Integration;

    /// <summary>Events written before this kind existed are shown (and filtered) by what the account is.</summary>
    public static bool IsLegacy(string? actorType, string action) => actorType == Legacy || (actorType == Person && action == "sp.token");
}

/// <summary>What an event recorded during an agent's action is to that action.</summary>
public enum AuditPart
{
    /// <summary>The module's own record of the action: it is the action's row.</summary>
    Own,
    /// <summary>Something done on the way (a query it ran, the sources an answer used): a row of its own.</summary>
    Side,
    /// <summary>A permission check: kept, unless the action's row already says the same about that resource.</summary>
    Check,
}

/// <summary>
/// One action of an agent (a write request or a hub call). Events recorded while it runs are held here and written when
/// it ends, so the action's row carries the outcome. One action has one row of its own; the queries it ran and what it
/// was allowed or refused to read on the way stay on the record next to it.
/// </summary>
public sealed class AgentActionScope
{
    private static readonly AsyncLocal<AgentActionScope?> Ambient = new();
    public static AgentActionScope? Current => Ambient.Value is { Closed: false } s ? s : null;

    public required long UserId { get; init; }
    public required long CompanyId { get; init; }
    public required string Action { get; init; }
    public required string Kind { get; set; }
    public string ResourceId { get; set; } = "-";
    public string? ResourceName { get; set; }
    public string Method { get; init; } = "post";
    /// <summary>Set for requests that only speak a protocol (MCP initialize, tools/list): no row of their own.</summary>
    public bool Skip { get; set; }
    /// <summary>Practice mode refused this request: its step says so, and a step the guard wrote itself is not written twice.</summary>
    public bool PracticeRefused { get; set; }
    public bool StepRecorded { get; set; }
    public bool Closed { get; private set; }
    /// <summary>What the acted-on resource belongs to (an ontology action's product): named on the action's row, and
    /// being allowed to reach it is part of the action, not a row of its own.</summary>
    public (string Kind, string Id)? Parent { get; init; }

    /// <summary>The actions whose whole point is a query: there the query.run event is the action's row.</summary>
    private static readonly HashSet<string> QueryActions = new(StringComparer.Ordinal)
    {
        "repository.ExecuteRepositoryQuery", "repository.GridQuery", "repository.ExecuteRepositoryQueryArrow",
        "dashboard.ExecuteRawSql", "agent.ExecuteKpiQuery",
    };

    private readonly List<(AccessEventDb Row, AuditPart Part)> _events = new();
    private readonly List<(string Id, string? Name, string? Failure)> _targets = new();
    private string? _refused;

    /// <summary>
    /// For actions that name their resources in the request body (bulk deletes), where the route says nothing: each
    /// resource gets its own row. <paramref name="failure"/> is set for one that was not acted on.
    /// </summary>
    public void Target(string id, string? name, string? failure = null)
    {
        lock (_events) _targets.Add((id.Length > 100 ? id[..100] : id, name, failure));
    }

    public void Add(AccessEventDb row, AuditPart part)
    {
        if (part == AuditPart.Side && row.Action == "query.run" && QueryActions.Contains(Action)) part = AuditPart.Own;
        lock (_events) _events.Add((row, part));
    }

    /// <summary>Marks the latest recorded event as "denied" or "failed" when the response itself won't say so.</summary>
    public void MarkLast(string result)
    {
        lock (_events)
        {
            var last = _events.LastOrDefault(e => e.Part == AuditPart.Own).Row;
            if (last != null) (last.Allowed, last.Via) = (false, result);
        }
    }

    /// <summary>For a refusal that is thrown as an error: the action was denied, not broken.</summary>
    public void Refuse() => _refused = "denied";

    public static AgentActionScope Begin(AgentActionScope scope) => (Ambient.Value = scope);

    public static string? ResultOf(int status) => status is 401 or 403 ? "denied" : status >= 400 ? "failed" : null;

    /// <summary>The rows this action leaves behind. <paramref name="failure"/> is null, "denied" or "failed".</summary>
    public List<AccessEventDb> Close(string? failure, Func<AccessEventDb> blank)
    {
        lock (_events)
        {
            Closed = true;
            Ambient.Value = null;
            failure = _refused ?? failure;
            var rows = _events.Where(e => e.Part == AuditPart.Own).Select(e => e.Row).ToList();
            if (rows.Count == 0 && !Skip)
            {
                var refused = _events.Where(e => e.Part == AuditPart.Check).Select(e => e.Row).FirstOrDefault(r => !r.Allowed);
                var named = ResourceId != "-" || ResourceName != null;
                if (_targets.Count > 0)
                    rows.AddRange(_targets.Select(t => ActionRow(blank(), Kind, t.Id, t.Name, failure ?? t.Failure)));
                else if (!named && refused != null)
                    rows.Add(ActionRow(blank(), refused.ResourceKind, refused.ResourceId, null, failure));
                else
                    rows.Add(ActionRow(blank(), Kind, ResourceId, ResourceName, failure));
            }
            if (failure != null)
                foreach (var r in rows.Where(r => r.Allowed))
                    (r.Allowed, r.Via) = (false, failure);
            // side events and checks keep their own outcome. A check is left out only when an action row already names
            // that resource and doesn't claim success over a refusal; the same check twice in one action is one row.
            var checks = _events.Where(e => e.Part == AuditPart.Check).Select(e => e.Row)
                .Where(c => !rows.Any(r => r.ResourceKind == c.ResourceKind && r.ResourceId == c.ResourceId && (c.Allowed || !r.Allowed)))
                .DistinctBy(c => (c.ResourceKind, c.ResourceId, c.Action, c.Allowed))
                .ToList();
            // a query is one row: what it was allowed to read on the way is named on the query.run row itself
            if (QueryActions.Contains(Action) && rows.FirstOrDefault(r => r.Action == "query.run") is { } query)
            {
                foreach (var c in checks.Where(c => c.Allowed)) Reference(query, c);
                checks.RemoveAll(c => c.Allowed);
            }
            if (Parent is { } parent) checks.RemoveAll(c => c.Allowed && c.ResourceKind == parent.Kind && c.ResourceId == parent.Id);
            rows.AddRange(_events.Where(e => e.Part == AuditPart.Side).Select(e => e.Row));
            rows.AddRange(checks);
            return rows;
        }
    }

    private AccessEventDb ActionRow(AccessEventDb row, string kind, string id, string? name, string? failure)
    {
        (row.ResourceKind, row.ResourceId, row.Action, row.Allowed, row.Via) = (kind, id, Action, failure == null, failure ?? Method);
        var detail = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(name)) detail[AuditChangesFilter.NameKey] = name.Length > 200 ? name[..200] : name; // first: read back as the name
        if (Parent is { } parent) detail[parent.Kind] = parent.Id;
        if (detail.Count > 0) row.Detail = JsonSerializer.Serialize(detail);
        return row;
    }

    /// <summary>Adds "table x" / "product 7" to a query.run row's references, once each.</summary>
    private static void Reference(AccessEventDb query, AccessEventDb check)
    {
        if (check.ResourceKind == query.ResourceKind) return; // the connection the row is already about
        var reference = $"{(check.ResourceKind == ResourceGrantKinds.Repository ? "table" : check.ResourceKind)} {check.ResourceId}";
        var parts = (query.Detail ?? "").Split(" · ", StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Contains(reference)) return;
        parts.Add(reference);
        var detail = string.Join(" · ", parts);
        if (detail.Length <= 512) query.Detail = detail;
    }

    /// <summary>What goes before the SQL in a query.run detail: everything after the first one is query text.</summary>
    private const string SqlStarts = " · sql: ";

    /// <summary>A query.run detail: "sql#hash · table x · product 7 · sql: select …".</summary>
    public static string QueryDetail(string sql, string? table, string? product)
    {
        var text = sql.Trim();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..12];
        var references = (table != null ? $" · table {table}" : "") + (product != null ? $" · product {product}" : "");
        return $"sql#{hash}{references}{SqlStarts}{(text.Length > 300 ? text[..300] + "…" : text)}";
    }

    /// <summary>
    /// The steps of an ontology action run. Their detail is built from names, the row key and the run key
    /// (ActionAuditDetail), and each is a row of its own next to the request's row, which they never replace.
    /// </summary>
    public static bool IsActionStep(string action) =>
        action is "action.request" or "action.approve" or "action.reject" or "action.undo" or "action.failed";

    /// <summary>
    /// Least data: an agent's event holds names and references, never message text, file contents, query text,
    /// tool arguments or secrets.
    /// </summary>
    public static string? SafeDetail(string action, string? via, string? detail)
    {
        if (string.IsNullOrEmpty(detail)) return null;
        if (action == "query.run")
        {
            // keep the references, drop the SQL: it is cut off first, whatever it starts with
            var sql = detail.IndexOf(SqlStarts, StringComparison.Ordinal);
            var parts = (sql < 0 ? detail : detail[..sql]).Split(" · ");
            return string.Join(" · ", parts.TakeWhile((p, i) => i == 0 || p.StartsWith("table ") || p.StartsWith("product ")));
        }
        if (action == "chat.sources") return SourcesOnly(detail);
        // the cross-module agent tools write "code=ok · product 7 · rows 200": fixed words, ids and counts, never values
        if (action.StartsWith("mcp.") && Regex.IsMatch(detail, @"^code=[a-z_]+(?: · [a-z_]+ [A-Za-z0-9_.:\-]+)*$")) return detail;
        if (action.StartsWith("request."))
        {
            // the request's number, days and end date stay; the reason and the rejection note are free text
            var references = Regex.Match(detail, action switch
            {
                "request.create" => @"^request #\d+: \d+ days",
                "request.approve" => @"^request #\d+: access until [\d :-]+ UTC",
                _ => @"^request #\d+",
            });
            return references.Success ? references.Value : null;
        }
        if (IsActionStep(action) || action.StartsWith("sp.")|| action.StartsWith("grant.") || action.StartsWith("generalAccess.") || action.StartsWith("promotion.") || action == "audit.export")
            return detail;
        // a queued request's trail is found by "event N": keep that reference, never what follows it
        if (action.StartsWith("agent.") && Regex.Match(detail, "^event [0-9]+(?=:|$)") is { Success: true } request)
            return request.Value;
        const string text = "\"(?:[^\"\\\\]|\\\\.)*\"";
        // a ceremony step also keeps who (or which schedule) started it: a name, never content
        var kept = action.StartsWith("ceremony.") ? "(?:,\"" + StartedByKey + "\":" + text + ")?" : "";
        var name = Regex.Match(detail, "^\\{\"" + AuditChangesFilter.NameKey + "\":" + text + kept);
        return name.Success ? name.Value + "}" : null;
    }

    public const string StartedByKey = "startedBy";

    /// <summary>
    /// Which sources answered, were skipped (fixed wording) or found nothing. The thread's title and the router's
    /// reason are left out: both can repeat the question.
    /// </summary>
    private static string? SourcesOnly(string detail)
    {
        try
        {
            var all = JsonSerializer.Deserialize<Dictionary<string, string>>(detail);
            var kept = all?.Where(p => p.Key is "asked" or "skipped" or "foundNothing").ToDictionary(p => p.Key, p => p.Value);
            return kept is { Count: > 0 }
                ? JsonSerializer.Serialize(kept, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
                : null;
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>Opens and closes the <see cref="AgentActionScope"/> around requests and hub calls made by agents.</summary>
public static class AgentAudit
{
    /// <summary>Hub methods that only read: not actions. Everything else an agent calls is recorded.</summary>
    public static readonly IReadOnlyDictionary<string, string> ReadOnlyHubMethods = new Dictionary<string, string>
    {
        ["SearchHub.WorkStatus"] = "reads the status of work already asked for",
        ["DashboardHub.GetSourceDefinitions"] = "reads dataset definitions",
        ["AgentHub.GetFilterValuesForColumn"] = "reads filter values (its SQL run is still recorded as query.run)",
        ["CollabHub.Typing"] = "a transient typing indicator; nothing is stored or sent as a message",
    };

    /// <summary>The scope for this action when the caller is an agent, otherwise null. Never throws.</summary>
    private static async Task<AgentActionScope?> ScopeForAsync(ClaimsPrincipal user, IServiceProvider services, Func<long, Task<AgentActionScope>> build)
    {
        try
        {
            if (user.FindFirst("principal_type")?.Value != "service") return null;
            if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                || !long.TryParse(user.FindFirstValue("company_id"), out var companyId)) return null;
            var log = services.GetRequiredService<AccessEventLog>();
            if (await log.AccountActorAsync(userId) != AuditActors.Agent) return null;
            var scope = await build(companyId);
            return scope;
        }
        catch (Exception ex)
        {
            services.GetService<ILogger<AccessEventLog>>()?.LogWarning(ex, "Could not start agent auditing");
            return null;
        }
    }

    private static async Task FinishAsync(AgentActionScope scope, string? failure, IServiceProvider services)
    {
        try { await services.GetRequiredService<AccessEventLog>().CompleteAsync(scope, failure); }
        catch (Exception ex) { services.GetService<ILogger<AccessEventLog>>()?.LogWarning(ex, "Could not record agent action"); }
    }

    public static bool IsWrite(string method) =>
        HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);

    /// <summary>
    /// Middleware body. Sits around authorization so refusals are recorded too. Every write request an agent makes
    /// leaves at least one event, whether or not the endpoint records anything itself.
    /// </summary>
    public static async Task InvokeAsync(HttpContext ctx, RequestDelegate next)
    {
        var endpoint = ctx.GetEndpoint();
        AgentActionScope? scope = null;
        if (IsWrite(ctx.Request.Method) && endpoint?.Metadata.GetMetadata<HubMetadata>() == null)
        {
            var action = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>();
            scope = await ScopeForAsync(ctx.User, ctx.RequestServices, async companyId =>
            {
                var template = action?.AttributeRouteInfo?.Template ?? "";
                var area = action?.ControllerName ?? "request";
                var (kind, id, name) = await ResourceAsync(ctx, companyId, area, template);
                return new AgentActionScope
                {
                    UserId = long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!),
                    CompanyId = companyId,
                    Action = $"{area.ToLowerInvariant()}.{action?.ActionName ?? ctx.Request.Method.ToLowerInvariant()}",
                    Kind = kind, ResourceId = id, ResourceName = name,
                    Method = ctx.Request.Method.ToLowerInvariant(),
                    Parent = area == "OntologyActions" && ctx.Request.RouteValues["id"]?.ToString() is { Length: > 0 } product
                        ? (ResourceGrantKinds.Product, product) : null,
                };
            });
        }
        if (scope == null) { await next(ctx); return; }
        AgentActionScope.Begin(scope);
        var threw = true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var startedAt = DateTime.UtcNow;
        try
        {
            await next(ctx);
            threw = false;
        }
        finally
        {
            var failure = threw ? "failed" : AgentActionScope.ResultOf(ctx.Response.StatusCode);
            await FinishAsync(scope, failure, ctx.RequestServices);
            await StepAsync(scope, failure, (int)clock.ElapsedMilliseconds, ctx.RequestServices, startedAt);
        }
    }

    /// <summary>
    /// The run timeline's step for an agent's write request. The queue (claim, reply), the MCP tools and the approvals the
    /// agent asks for record their own steps with more to say; the rest of what an agent calls is one step here.
    /// </summary>
    private static async Task StepAsync(AgentActionScope scope, string? failure, int ms, IServiceProvider services, DateTime startedAt)
    {
        if (scope.Skip || scope.StepRecorded || scope.Action.StartsWith("agentevents.", StringComparison.OrdinalIgnoreCase) || scope.Action.StartsWith("ontologymcp.", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(scope.Action, "approvals.Create", StringComparison.OrdinalIgnoreCase) && failure == null)) return;
        if (services.GetService<Agents.AgentRunRecorder>() is not { } recorder) return;
        var named = scope.ResourceId != "-";
        await recorder.RecordAsync(scope.CompanyId, scope.UserId, new Agents.AgentStep(Agents.AgentStepWords.Call, Agents.AgentStepWords.OutcomeOf(failure),
            Tool: scope.Action, TargetKind: named ? scope.Kind : null, TargetId: named ? scope.ResourceId : null,
            ErrorCode: scope.PracticeRefused ? Agents.PracticeMode.Code : Agents.AgentStepWords.CodeOf(failure), DurationMs: ms, UsageFrom: startedAt));
    }

    public static async ValueTask<object?> InvokeHubAsync(ClaimsPrincipal? user, IServiceProvider services, string hub, string method, Func<ValueTask<object?>> next)
    {
        var scope = user == null || ReadOnlyHubMethods.ContainsKey($"{hub}.{method}") ? null
            : await ScopeForAsync(user, services, companyId => Task.FromResult(new AgentActionScope
            {
                UserId = long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!),
                CompanyId = companyId,
                Action = $"{hub.Replace("Hub", "").ToLowerInvariant()}.{method}",
                Kind = hub == "DashboardHub" ? "bi_board" : hub == "CollabHub" ? "channel" : "chat",
            }));
        if (scope == null) return await next();
        AgentActionScope.Begin(scope);
        var failure = "failed";
        try
        {
            var result = await next();
            failure = OutcomeOf(result);
            return result;
        }
        finally
        {
            await FinishAsync(scope, failure, services);
        }
    }

    /// <summary>Hubs often refuse or fail by answering, not throwing: the answer says how the call ended.</summary>
    private static string? OutcomeOf(object? result) => result switch
    {
        Conversation c => c.AuditResult ?? (c.Type == "error" ? "failed" : null),
        IntelligenceResponse { Success: false } => "failed",
        IntelligenceResponse r => OutcomeOf(r.Data),
        _ => null,
    };

    /// <summary>The MVC result filter and the hub filter that auditing needs.</summary>
    public static IServiceCollection AddAgentAudit(this IServiceCollection services)
    {
        services.Configure<MvcOptions>(o => o.Filters.Add(new AgentAuditResultFilter()));
        services.Configure<HubOptions>(o =>
        {
            Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter(o, new AgentAuditHubFilter());
            Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter(o, new Agents.PracticeHubFilter()); // after the audit: a refusal is recorded
        });
        return services;
    }

    /// <summary>Authorization with the agent recorder around it, so refusals are recorded too. The order matters.</summary>
    public static IApplicationBuilder UseAuthorizationWithAgentAudit(this IApplicationBuilder app)
    {
        app.Use(next => ctx => InvokeAsync(ctx, next));
        // practice mode: inside the audit (a refusal is recorded) and before authorization and any controller
        app.Use(next => ctx => Agents.PracticeGuard.InvokeAsync(ctx, next));
        return app.UseAuthorization();
    }

    /// <summary>What a request is about, from its route: looked up before the action runs, so deletes keep the name.</summary>
    private static async Task<(string Kind, string Id, string? Name)> ResourceAsync(HttpContext ctx, long companyId, string area, string template)
    {
        var route = ctx.Request.RouteValues;
        // never "token": public-link tokens are secrets
        bool Has(string part) => template.Contains(part, StringComparison.OrdinalIgnoreCase);
        // an ontology action's route starts with the product's id; the action (or its run) is what was acted on
        var keys = new[] { "id", "key", "userId", "roleId", "teamKey", "actionId", "run", "rid" };
        if (area == "OntologyActions") keys = new[] { "actionId", "run", "id" };
        var id = keys.Select(k => route.TryGetValue(k, out var v) ? v?.ToString() : null).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "-";
        // a new page inside a space: the route's id is the space's, never a page's. The page comes from the result.
        if (area == "Wiki" && Has("spaces/{id") && Has("}/pages")) id = "-";
        var kind = area switch
        {
            "Collab" or "CollabCompanion" => Has("chat/messages") ? "message" : Has("chat/") ? "channel" : Has("meetings") ? "meeting" : Has("recordings") ? "recording" : Has("mail") ? "mail" : "collab",
            "WorkIq" => Has("templates") ? "template" : Has("labels") ? "label" : Has("devices") ? "device" : "file",
            "Wiki" => Has("pages") ? "wikipage" : "wikispace",
            "Bi" or "BoardDelivery" or "BoardCalculations" => ResourceGrantKinds.BiBoard,
            "Explorer" or "ExplorerAi" => ResourceGrantKinds.Explorer, // the kind its checks and grants use
            "Repository" => ResourceGrantKinds.Repository,
            "Connections" => ResourceGrantKinds.Connection,
            "Products" or "SemanticView" or "OssieSemantics" or "DecisionIq" or "OntologyAutomations" => ResourceGrantKinds.Product,
            "OntologyActions" => "ontologyaction",
            "PulseIq" or "Work" or "Threads" => "pulseiq",
            _ => area.ToLowerInvariant(),
        };
        string? name = null;
        try
        {
            var db = ctx.RequestServices.GetRequiredService<AppDbContext>();
            var isGuid = Guid.TryParse(id, out var g);
            var isLong = long.TryParse(id, out var n);
            name = kind switch
            {
                "channel" when isGuid => await db.CollabChannels.Where(c => c.Id == g && c.CompanyId == companyId).Select(c => c.Name ?? "Direct message").FirstOrDefaultAsync(),
                "message" when isLong => await (from m in db.CollabMessages
                                                join c in db.CollabChannels on m.ChannelId equals c.Id
                                                where m.Id == n && c.CompanyId == companyId
                                                select c.Name ?? "Direct message").FirstOrDefaultAsync(),
                "meeting" when isGuid => await db.CollabMeetings.Where(m => m.Id == g && m.CompanyId == companyId).Select(m => m.Title).FirstOrDefaultAsync(),
                "file" when isGuid => await db.WorkIqFiles.Where(f => f.Id == g && f.CompanyId == companyId).Select(f => f.Name).FirstOrDefaultAsync(),
                "wikipage" when isLong => await (from p in db.WikiPages
                                                 join s in db.WikiSpaces on p.SpaceId equals s.Id
                                                 where p.Id == n && s.CompanyId == companyId
                                                 select p.Title).FirstOrDefaultAsync(),
                "wikispace" when isLong => await db.WikiSpaces.Where(s => s.Id == n && s.CompanyId == companyId).Select(s => s.Name).FirstOrDefaultAsync(),
                ResourceGrantKinds.Explorer when isLong => await db.Explorers.Where(e => e.Id == n && e.CompanyId == companyId).Select(e => e.Name).FirstOrDefaultAsync(),
                ResourceGrantKinds.Product when isLong => await db.Products.Where(p => p.Id == n && p.CompanyId == companyId).Select(p => p.Name).FirstOrDefaultAsync(),
                _ => null,
            };
        }
        catch (Exception) { /* names are a convenience */ }
        return (kind, id, name);
    }
}

/// <summary>Gives an agent's action the name and id of what it returned (a new document, a new page...).</summary>
public sealed class AgentAuditResultFilter : IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (AgentActionScope.Current is not { } scope || context.Result is not ObjectResult { Value: { } value }) return;
        var (id, name) = AuditChangesFilter.FromResult(value, scope.ResourceId == "-" ? null : scope.ResourceId);
        if (id == null) return;
        if (scope.ResourceId == "-") scope.ResourceId = id;
        scope.ResourceName ??= name;
    }

    public void OnResultExecuted(ResultExecutedContext context) { }
}

/// <summary>Hub calls by agents are recorded like requests.</summary>
public sealed class AgentAuditHubFilter : IHubFilter
{
    public ValueTask<object?> InvokeMethodAsync(HubInvocationContext ctx, Func<HubInvocationContext, ValueTask<object?>> next) =>
        AgentAudit.InvokeHubAsync(ctx.Context.User, ctx.ServiceProvider, ctx.Hub.GetType().Name, ctx.HubMethodName, () => next(ctx));
}
