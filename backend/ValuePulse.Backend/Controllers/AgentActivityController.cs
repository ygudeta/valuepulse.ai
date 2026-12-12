using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// What an AI agent did outside ValuePulse, on a command line: commands, file changes, web and tool calls, and attempts
/// that were blocked. The agent's runner reports them here so one audit log covers both places. An agent can only report
/// for itself: the account comes from its sign-in, never from the request.
/// </summary>
[ApiController]
[Route("audit/agent-activity")]
public sealed class AgentActivityController : ControllerBase
{
    public const int MaxEvents = 200;
    private readonly AccessEventLog _log;
    private readonly ICurrentUserContext _me;

    public AgentActivityController(AccessEventLog log, ICurrentUserContext me)
    {
        _log = log;
        _me = me;
    }

    public sealed record ActivityEvent(string? Id, DateTime At, string? Tool, string? Subject, string? Outcome);
    public sealed record ActivityReport(string? Session, string? Task, List<ActivityEvent>? Events);

    [HttpPost]
    public async Task<IActionResult> Report([FromBody] ActivityReport report, CancellationToken ct)
    {
        if (await _log.AccountActorAsync(_me.UserId) != AuditActors.Agent)
            return StatusCode(403, new { message = "Only an AI agent account can report command-line activity, and only its own." });
        if (report?.Events is not { Count: > 0 and <= MaxEvents } events)
            return BadRequest(new { message = $"Send 1 to {MaxEvents} events." });
        if (events.Any(e => e == null || string.IsNullOrWhiteSpace(e.Id) || string.IsNullOrWhiteSpace(e.Tool) || e.Outcome is not ("done" or "failed" or "blocked")))
            return BadRequest(new { message = "Each event needs an id, a tool and an outcome: done, failed or blocked." });
        var resource = string.IsNullOrWhiteSpace(report.Task) ? "-" : report.Task.Trim();
        var saved = await _log.WriteReportedAsync(_me.CompanyId, _me.UserId, resource, events.Select(e =>
            new AccessEventLog.Reported(e.Id!, e.At, ActionOf(e.Tool!), Clean(e.Tool is "Bash" or "Edit" or "Write" ? e.Subject : $"{e.Tool}: {e.Subject}"), e.Outcome!)).ToList(), ct);
        // the report is not an action of its own: its events are the record
        if (AgentActionScope.Current is { } scope) scope.Skip = true;
        return Ok(new { saved, skipped = events.Count - saved });
    }

    private static string ActionOf(string tool) => tool switch
    {
        "Bash" => "cli.command",
        "Edit" or "Write" or "MultiEdit" or "NotebookEdit" => "cli.edit",
        "Read" or "Glob" or "Grep" => "cli.read",
        "WebFetch" or "WebSearch" => "cli.web",
        _ => "cli.tool",
    };

    private static readonly (Regex Pattern, string With)[] Secrets =
    {
        (new(@"-----BEGIN[\s\S]*", RegexOptions.Compiled), "[secret]"),
        (new(@"\beyJ[\w-]{8,}\.[\w.-]+", RegexOptions.Compiled), "[secret]"),
        (new(@"\b(sk-[\w-]{12,}|gh[pousr]_\w{16,}|github_pat_\w{16,}|AKIA\w{12,}|xox[abprs]-[\w-]{8,}|dapi\w{16,}|AIza[\w-]{20,})", RegexOptions.Compiled), "[secret]"),
        (new(@"\b(bearer|basic)\s+[\w.~+/=-]{6,}", RegexOptions.Compiled | RegexOptions.IgnoreCase), "$1 [secret]"),
        (new(@"(://[^/\s:@]+:)[^@\s/]+@", RegexOptions.Compiled), "$1[secret]@"),
        (new(@"([\w-]*(?:password|passwd|pwd|secret|token|api[_-]?key|access[_-]?key|credential|cookie)[\w-]*[""']?\s*[=:]\s*)(""[^""]*""|'[^']*'|[^\s""'&;,}]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase), "$1[secret]"),
    };

    /// <summary>The runner removes secrets before sending; this is the second check, so a careless runner can't store one.</summary>
    private static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Length > 4000 ? text[..4000] : text;
        foreach (var (pattern, with) in Secrets) text = pattern.Replace(text, with);
        return text.Trim();
    }
}
