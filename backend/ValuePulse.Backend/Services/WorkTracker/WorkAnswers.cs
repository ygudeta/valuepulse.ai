using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.WorkTracker;

public enum WorkQuestion { Blocked, NeedsMe, WorkingOn, Doing, Finished }

/// <summary>A group of answer cards: one person or agent, or one status when a single person was asked about.</summary>
public sealed record WorkAnswerGroup(string Title, object? Who, List<object> Items);
public sealed record WorkAnswer(string Summary, List<WorkAnswerGroup> Groups, int Total, int More, string? BoardLink);

/// <summary>
/// Plain questions about work ("what is blocked?", "what is Relay doing?"). Recognised by their wording and answered
/// only from the permission-checked queries, run as the asker: no model writes or picks an item.
/// </summary>
public sealed partial class WorkTrackerService
{
    public const int AnswerLimit = 20;

    /// <summary>The kind of work question, and the name or topic it is about. Null for anything else.</summary>
    public static (WorkQuestion Kind, string Subject)? ParseQuestion(string? text)
    {
        var q = Regex.Replace((text ?? "").Trim().TrimEnd('?', '.', '!', ' '), @"\s+", " ");
        if (q.Length is 0 or > 200) return null;
        Match M(string pattern) => Regex.Match(q, "^(?:please )?(?:" + pattern + ")$", RegexOptions.IgnoreCase);
        const string things = "(?:work )?(?:items?|tasks?|tickets?|work)";
        if (M($"(?:what(?:'s| is)?|what are|which {things} (?:are|is)|show(?: me)?(?: what(?:'s| is))?|list)(?: currently| the)? blocked(?: {things})?(?: right now| now| today)?").Success)
            return (WorkQuestion.Blocked, "");
        if (M($"(?:which|what)(?: {things})? (?:needs?|(?:is|are) waiting (?:on|for)) (?:me|my (?:attention|review))(?: today| now)?").Success)
            return (WorkQuestion.NeedsMe, "");
        if (M("who(?:'s| is| are)(?: currently)? working on (?:the )?(?<x>.+?)(?: right now| now| today)?") is { Success: true } on)
            return (WorkQuestion.WorkingOn, on.Groups["x"].Value);
        if (M("what(?:'s| is| am| are) (?<x>.+?) (?:doing|working on)(?: right now| now| today| this week)?") is { Success: true } doing)
            return (WorkQuestion.Doing, doing.Groups["x"].Value);
        if (M("what (?:did|has|have) (?<x>.+?) (?:finish(?:ed)?|complet(?:e|ed)|ship(?:ped)?|get done|done)(?: this week| so far this week)?") is { Success: true } done)
            return (WorkQuestion.Finished, done.Groups["x"].Value);
        return null;
    }

    private static string ShortName(string name) => Regex.Replace(name, @"\s*\(ai agent\)\s*$", "", RegexOptions.IgnoreCase).Trim();

    private async Task<List<UserDB>> NamedAsync(WorkActor a, string name, CancellationToken ct)
    {
        var wanted = ShortName(name.Trim().TrimStart('@'));
        var all = await Assignable(a.CompanyId).ToListAsync(ct);
        if (wanted.Equals("i", StringComparison.OrdinalIgnoreCase)) return all.Where(u => u.Id == a.UserId).ToList();
        var exact = all.Where(u => ShortName(u.Name).Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return exact.Count > 0 ? exact : all.Where(u => ShortName(u.Name).Split(' ')[0].Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Whether PulseIQ should answer this from the work tracker. "What is revenue doing?" is about data: a name nobody
    /// has counts only when it is written like a name.
    /// </summary>
    public async Task<bool> IsWorkQuestionAsync(WorkActor a, string? text, CancellationToken ct = default)
    {
        if (ParseQuestion(text) is not { } p) return false;
        if (p.Kind is not (WorkQuestion.Doing or WorkQuestion.Finished)) return true;
        var named = Regex.IsMatch(p.Subject, @"^(I|@?\p{Lu}[\p{L}\d_-]*( \p{Lu}[\p{L}\d_-]*)?)$");
        if (named || !a.CanRead) return named;
        return (await NamedAsync(a, p.Subject, ct)).Count > 0;
    }

    private static string Count(int n) => n == 1 ? "1 item" : $"{n} items";

    /// <returns>Null when the text isn't a question about work.</returns>
    public async Task<WorkAnswer?> AskAsync(WorkActor a, string? text, string? timeZone, CancellationToken ct = default)
    {
        if (ParseQuestion(text) is not { } p || !await IsWorkQuestionAsync(a, text, ct)) return null;
        // said plainly, with no titles and no counts
        if (!a.CanRead)
        {
            await AuditAsync(a, "workitem", null, "work.ask", false, p.Kind.ToString(), ct);
            return new WorkAnswer("You have no access to work items.", new(), 0, 0, null);
        }
        var items = Items(a.CompanyId);
        const string board = "/workiq/work?project=all";
        switch (p.Kind)
        {
            case WorkQuestion.Blocked:
            {
                var rows = await Newest(await NarrowAsync(a, items, new ItemFilter(Blocked: true), ct), ct);
                var summary = rows.Count == 0 ? "Nothing is blocked." : rows.Count == 1 ? "1 item is blocked." : $"{rows.Count} items are blocked.";
                return await ByPersonAsync(a, rows, summary, board + "&blocked=1", ct);
            }
            case WorkQuestion.NeedsMe:
            {
                var rows = await Newest(await NarrowAsync(a, items, new ItemFilter(NeedsMe: true), ct), ct);
                var summary = rows.Count == 0 ? "Nothing needs you right now." : rows.Count == 1 ? "1 item needs you." : $"{rows.Count} items need you.";
                return await ByPersonAsync(a, rows, summary, board + "&needsMe=1", ct);
            }
            case WorkQuestion.WorkingOn:
            {
                var topic = p.Subject.Trim().Trim('"', '“', '”', '\'');
                var found = await Newest(await MatchingAsync(a, items, topic, ct), ct);
                var active = found.Where(i => i.Status is "InProgress" or "InReview").ToList();
                var link = board + "&q=" + Uri.EscapeDataString(topic);
                if (active.Count > 0) return await ByPersonAsync(a, active, $"{Count(active.Count)} matching “{topic}” in progress or in review.", link, ct);
                if (found.Count == 0) return new WorkAnswer($"Nothing matches “{topic}”.", new(), 0, 0, null);
                return await ByPersonAsync(a, found, $"Nobody is working on “{topic}” right now. These are other matches.", link, ct);
            }
            default:
            {
                var users = await NamedAsync(a, p.Subject, ct);
                if (users.Count == 0) return new WorkAnswer($"No person or AI agent named “{p.Subject}” was found.", new(), 0, 0, null);
                if (users.Count > 1)
                    return new WorkAnswer($"More than one matches “{p.Subject}”: {string.Join(", ", users.Select(u => u.Name))}. Which one do you mean?", new(), 0, 0, null);
                var user = users[0];
                var name = ShortName(user.Name);
                var finished = p.Kind == WorkQuestion.Finished;
                var rows = finished
                    ? await Newest(FinishedBy(a.CompanyId, user.Id, WeekStartUtc(timeZone, DateTime.UtcNow)), ct)
                    : await Newest(items.Where(i => i.AssigneeId == user.Id && i.Status != "Done"
                        && (i.Status == "InProgress" || i.Status == "InReview" || _db.WorkItemBlocks.Any(b => b.CompanyId == a.CompanyId && b.ItemId == i.Id))), ct);
                var summary = finished
                    ? rows.Count == 0 ? $"{name} has finished nothing this week." : $"{name} finished {Count(rows.Count)} this week."
                    : rows.Count == 0 ? $"{name} has nothing in progress, in review or blocked." : $"{name} has {Count(rows.Count)} in progress, in review or blocked.";
                var shown = rows.Take(AnswerLimit).ToList();
                var who = new { id = user.Id.ToString(), name = user.Name, kind = user.Kind == "service" ? "agent" : "person" };
                var groups = new List<WorkAnswerGroup>();
                foreach (var (status, title) in new[] { ("InProgress", "In progress"), ("InReview", "In review"), ("Backlog", "Blocked in backlog"), ("Done", "Done") })
                {
                    var set = shown.Where(i => i.Status == status).ToList();
                    if (set.Count > 0) groups.Add(new WorkAnswerGroup(title, who, await ViewsAsync(a, set, ct)));
                }
                return new WorkAnswer(summary, groups, rows.Count, rows.Count - shown.Count, rows.Count == 0 ? null : $"{board}&assignee={user.Id}");
            }
        }
    }

    private async Task<WorkAnswer> ByPersonAsync(WorkActor a, List<WorkItemDb> rows, string summary, string link, CancellationToken ct)
    {
        var shown = rows.Take(AnswerLimit).ToList();
        var people = await PeopleAsync(a.CompanyId, shown.Select(i => i.AssigneeId ?? 0), ct);
        var groups = new List<WorkAnswerGroup>();
        foreach (var set in shown.GroupBy(i => i.AssigneeId ?? 0).OrderBy(g => people.TryGetValue(g.Key, out var n) ? n.Name : "￿"))
            groups.Add(new WorkAnswerGroup(people.TryGetValue(set.Key, out var person) ? person.Name : "Unassigned", Who(people, set.Key), await ViewsAsync(a, set.ToList(), ct)));
        return new WorkAnswer(summary, groups, rows.Count, rows.Count - shown.Count, rows.Count == 0 ? null : link);
    }
}
