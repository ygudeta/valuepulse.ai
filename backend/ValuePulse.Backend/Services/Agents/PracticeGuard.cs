using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Agents;

/// <summary>Practice mode: in force for an agent from the moment it claims a practice event until that event is done, failed or its lease ends.</summary>
public static class PracticeMode
{
    public const string Source = "practice", Code = "practice_mode";

    /// <summary>The practice event this agent is working on right now, or null. Live events wait while one exists.</summary>
    public static async Task<long?> ActiveAsync(AppDbContext db, long agentId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        return await db.AgentEvents.AsNoTracking()
            .Where(e => e.AgentId == agentId && e.Source == Source && e.State == "in_progress" && e.LeaseUntil > now)
            .OrderByDescending(e => e.ClaimedAt).Select(e => (long?)e.Id).FirstOrDefaultAsync(ct);
    }
}

/// <summary>
/// The one central check that decides what an agent's token may do in practice mode. It fails closed: a request that is
/// not named below is refused. Allowed: reads (GET, HEAD, OPTIONS), the token endpoint and the hub handshake, claim,
/// reply, done and fail on the practice event itself, the approval request (recorded on the timeline, never created),
/// and tools that the catalogue lists as read-only.
/// </summary>
public static class PracticeGuard
{
    public sealed record Verdict(bool Allow, List<string> Refused);

    private static readonly Regex EventCall = new(@"^/agent/events/(\d+)/(ack|reply|done|fail)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ToolCall = new(@"^/api/agent-tools/([A-Za-z0-9_]{1,64})$", RegexOptions.Compiled);
    private static readonly Regex ToolName = new("^[A-Za-z0-9_]{1,64}$", RegexOptions.Compiled);

    public static bool IsReadOnlyTool(string? name) =>
        name != null && ToolName.IsMatch(name) && AgentToolCatalogue.IsMapped(name) && !AgentToolCatalogue.MetaFor(name).Write;

    public static bool IsRead(string method) =>
        HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);

    /// <summary>Decides one request. <paramref name="mcpBody"/> is the JSON-RPC body of POST /mcp (null when unreadable).</summary>
    public static Verdict Decide(string method, string path, long activeEventId, string? mcpBody)
    {
        if (IsRead(method)) return new(true, new());
        var p = "/" + path.Trim('/');
        var refused = new List<string>();
        if (HttpMethods.IsPost(method))
        {
            if (p.Equals("/oauth/token", StringComparison.OrdinalIgnoreCase)) return new(true, refused);
            if (p.StartsWith("/hub", StringComparison.OrdinalIgnoreCase) && p.EndsWith("/negotiate", StringComparison.OrdinalIgnoreCase)) return new(true, refused);
            if (p.Equals("/api/approvals", StringComparison.OrdinalIgnoreCase)) return new(true, refused); // handled by the approvals controller
            var call = EventCall.Match(p);
            if (call.Success)
            {
                if (long.Parse(call.Groups[1].Value) == activeEventId) return new(true, refused);
                refused.Add("agent/events (another request)");
                return new(false, refused);
            }
            var tool = ToolCall.Match(p);
            if (tool.Success)
            {
                if (IsReadOnlyTool(tool.Groups[1].Value)) return new(true, refused);
                refused.Add(tool.Groups[1].Value);
                return new(false, refused);
            }
            if (p.Equals("/mcp", StringComparison.OrdinalIgnoreCase)) return DecideMcp(mcpBody);
        }
        refused.Add(Describe(method, p));
        return new(false, refused);
    }

    private static string Describe(string method, string p) => $"{method.ToUpperInvariant()} {(p.Length > 80 ? p[..80] : Regex.Replace(p, @"[^A-Za-z0-9_./{}-]", ""))}";

    private static Verdict DecideMcp(string? body)
    {
        var refused = new List<string>();
        if (body == null) { refused.Add("mcp (unreadable request)"); return new(false, refused); }
        try
        {
            using var doc = JsonDocument.Parse(body);
            var messages = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : new List<JsonElement> { doc.RootElement };
            foreach (var m in messages)
            {
                if (m.ValueKind != JsonValueKind.Object) { refused.Add("mcp (unreadable request)"); continue; }
                var method = m.TryGetProperty("method", out var mm) && mm.ValueKind == JsonValueKind.String ? mm.GetString() : null;
                if (method == "tools/call")
                {
                    var name = m.TryGetProperty("params", out var ps) && ps.ValueKind == JsonValueKind.Object && ps.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                    if (!IsReadOnlyTool(name)) refused.Add(name != null && ToolName.IsMatch(name) ? name : "unknown");
                }
                // the rest of the protocol (initialize, tools/list, ping, notifications) changes nothing
                else if (method is not ("initialize" or "tools/list" or "ping" or "notifications/initialized" or "notifications/cancelled")) refused.Add("mcp (unknown method)");
            }
        }
        catch (JsonException) { refused.Add("mcp (unreadable request)"); }
        return new(refused.Count == 0, refused);
    }

    /// <summary>The middleware body. Runs inside the agent audit, so a refusal is recorded as the agent's refused action.</summary>
    public static async Task InvokeAsync(HttpContext ctx, RequestDelegate next)
    {
        if (ctx.User.FindFirst("principal_type")?.Value != "service" || IsRead(ctx.Request.Method)
            || !long.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId))
        { await next(ctx); return; }
        var db = ctx.RequestServices.GetRequiredService<AppDbContext>();
        if (await PracticeMode.ActiveAsync(db, agentId, ctx.RequestAborted) is not long active) { await next(ctx); return; }

        string? body = null;
        var path = ctx.Request.Path.Value ?? "/";
        if (HttpMethods.IsPost(ctx.Request.Method) && path.TrimEnd('/').Equals("/mcp", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Request.EnableBuffering();
            using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8, false, 1024, leaveOpen: true);
            var buffer = new char[256 * 1024 + 1];
            var n = await reader.ReadBlockAsync(buffer, 0, buffer.Length);
            ctx.Request.Body.Position = 0;
            if (n <= 256 * 1024) body = new string(buffer, 0, n);
        }
        var verdict = Decide(ctx.Request.Method, path, active, body);
        if (verdict.Allow) { await next(ctx); return; }

        if (AgentActionScope.Current is { } scope) scope.PracticeRefused = true;
        // the audit's own step names the route; the queue and the tool doors are skipped there, so they get theirs here
        if (path.StartsWith("/mcp", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/agent/events", StringComparison.OrdinalIgnoreCase))
        {
            if (AgentActionScope.Current is { } s) s.StepRecorded = true;
            var recorder = ctx.RequestServices.GetService<AgentRunRecorder>();
            if (recorder != null && long.TryParse(ctx.User.FindFirstValue("company_id"), out var companyId))
                foreach (var tool in verdict.Refused)
                    await recorder.RecordAsync(companyId, agentId, new AgentStep(AgentStepWords.Call, AgentStepWords.Refused, Tool: tool, ErrorCode: PracticeMode.Code), active);
        }
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        await ctx.Response.WriteAsJsonAsync(new
        {
            code = PracticeMode.Code,
            message = "Practice mode: this agent is answering a practice request, so it can read but nothing it does may change or send anything.",
            refused = verdict.Refused,
        });
    }
}

/// <summary>Hub calls by an agent in practice mode: only the read-only methods run.</summary>
public sealed class PracticeHubFilter : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext ctx, Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var user = ctx.Context.User;
        if (user?.FindFirst("principal_type")?.Value == "service" && long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var agentId)
            && !AgentAudit.ReadOnlyHubMethods.ContainsKey($"{ctx.Hub.GetType().Name}.{ctx.HubMethodName}")
            && await PracticeMode.ActiveAsync(ctx.ServiceProvider.GetRequiredService<AppDbContext>(), agentId) != null)
            throw new HubException($"{PracticeMode.Code}: practice mode refuses {ctx.Hub.GetType().Name}.{ctx.HubMethodName}");
        return await next(ctx);
    }
}
