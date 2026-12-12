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
        if (events.Any(e => e == null || !IsName(e.Id) || !IsName(e.Tool, 128) || e.Outcome is not ("done" or "failed" or "blocked")))
            return BadRequest(new { message = "Each event needs an id, a tool and an outcome: done, failed or blocked. " + NameRule });
        var resource = string.IsNullOrWhiteSpace(report.Task) ? "-" : report.Task.Trim();
        if (!IsName(resource)) return BadRequest(new { message = "The task must be a short reference, such as a ticket number. " + NameRule });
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

    private const string NameRule = "Ids and tasks are up to 64 (tools 128) letters, digits and . _ : # / - with no secrets.";

    /// <summary>Ids, tools and tasks are references, not text: they are shown as they are, so nothing else may hide in them.</summary>
    private static bool IsName(string? value, int max = 64) => value is { Length: > 0 } && value.Length <= max
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or ':' or '#' or '/' or '-') && Clean(value) == value;

    // NonBacktracking: the text comes from the caller, and no text may take more than linear time
    private static Regex Rx(string pattern) => new(pattern, RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private const string Value = @"(?:\\*""[^""]*""?|'[^']*'?|[^\s""']+)";
    private const string Word = "(?:password|passwd|pwd|passphrase|secret|token|credential|cookie|(?:api|access|account|private|signing|encryption)[_-]?key)";

    private static readonly (Regex Pattern, string With)[] Secrets =
    {
        (Rx(@"-----BEGIN[\s\S]*"), "[secret]"),
        (Rx(@"\beyJ[\w-]{8,}\.[\w.-]+"), "[secret]"),
        (Rx(@"\b(?:sk-[\w-]{12,}|gh[pousr]_\w{16,}|github_pat_\w{16,}|AKIA\w{12,}|xox[abprs]-[\w-]{8,}|dapi\w{16,}|AIza[\w-]{20,})"), "[secret]"),
        (Rx(@"((?:authorization|cookie)\s*:\s*)[^""'\r\n]+"), "$1[secret]"),
        (Rx(@"\b(bearer|basic)\s+[\w.~+/=-]{6,}"), "$1 [secret]"),
        // sign-in inside an address: user:password@, :password@ or token@
        (Rx(@"(://)[^/\s@""']+@"), "$1[secret]@"),
        (Rx(@"([?&]sig=)[^&\s""']+"), "$1[secret]"),
        // --password x, --token x; then name=value, name: value and JSON, also escaped inside a shell string
        (Rx(@"(\s--?[\w-]*" + Word + @"[\w-]*\s+)" + Value), "$1[secret]"),
        (Rx(@"([\w-]*" + Word + @"[\w-]*\\*[""']?\s*[=:]\s*)" + Value), "$1[secret]"),
        // curl -u name:password, curl -b name=value, mysql -ppassword, sshpass -p password
        (Rx(@"(\s(?:-[a-z]*u|--user|--proxy-user)[\s=]*[""']?)[^\s:""']*:[^\s""']+"), "$1[secret]"),
        (Rx(@"(\s(?:(?-i:-[a-zA-Z]*b)|--cookie)[\s=]*)(?:""[^""]*=[^""]*""?|'[^']*=[^']*'?|[^\s""'=]+=[^\s""']*)"), "$1[secret]"),
        (Rx(@"(\b(?:mysql|mysqldump|mysqladmin|mariadb)\b(?:""[^""]*""|'[^']*'|[^|;&""'\r\n])*\s-p)" + Value), "$1[secret]"),
        (Rx(@"(\bsshpass\s+-p\s*)" + Value), "$1[secret]"),
    };

    /// <summary>The runner removes secrets before sending; this is the second check, so a careless runner can't store one.</summary>
    private static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (text.Length > 4000) text = text[..(char.IsHighSurrogate(text[3999]) ? 3999 : 4000)]; // never half a character
        foreach (var (pattern, with) in Secrets) text = pattern.Replace(text, with);
        return text.Trim();
    }
}
