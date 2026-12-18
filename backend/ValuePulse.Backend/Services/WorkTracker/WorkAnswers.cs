using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.WorkTracker;

public enum WorkQuestion { Blocked, NeedsMe, WorkingOn, Doing, Finished, Overdue, EpicsAtRisk, AgentsDone }
public enum WorkWhen { None, Today, Yesterday, ThisWeek, LastWeek }

/// <summary>A work question as structured filters. Everything the answer counts comes from these, never from a model.</summary>
public sealed record WorkQuery(WorkQuestion Kind, string Subject = "", WorkWhen When = WorkWhen.None, bool OnlyMine = false, bool ByPerson = false);

/// <summary>A group of answer cards: one person or agent, one status, or one epic. Note is a short count line.</summary>
public sealed record WorkAnswerGroup(string Title, object? Who, List<object> Items, string? Note = null);
/// <summary>One way to answer a question that matched more than one person: the label and the question to ask.</summary>
public sealed record WorkChoice(string Label, string Question);
public sealed record WorkAnswer(string Summary, List<WorkAnswerGroup> Groups, int Total, int More, string? BoardLink,
    string? Filter = null, List<string>? Notes = null, List<WorkChoice>? Choices = null, List<string>? Chips = null);

/// <summary>
/// Plain questions about work ("what is blocked?", "what is Relay doing?", "which epics are at risk?"). Recognised by
/// their wording and answered only from the permission-checked queries, run as the asker: no model writes, counts or
/// picks an item. Follow-ups ("only mine", "by person") are folded into the question text, which keeps its filters.
/// </summary>
public sealed partial class WorkTrackerService
{
    public const int AnswerLimit = 20;

    private static readonly Regex FollowUp = new(
        @"^(?:please )?(?:(?<mine>only mine|just mine|mine only|only me|only my (?:items|cards|tasks))|(?<by>by person|per person|by assignee|group(?:ed)? by (?:person|assignee)))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string Normal(string? text) => Regex.Replace((text ?? "").Trim().TrimEnd('?', '.', '!', ' '), @"\s+", " ");

    private static WorkWhen WhenOf(string text) => text.ToLowerInvariant() switch
    {
        "today" => WorkWhen.Today,
        "yesterday" => WorkWhen.Yesterday,
        "last week" => WorkWhen.LastWeek,
        "this week" or "so far this week" => WorkWhen.ThisWeek,
        _ => WorkWhen.None,
    };

    /// <summary>The kind of work question, and the name or topic it is about. Null for anything else.</summary>
    public static (WorkQuestion Kind, string Subject)? ParseQuestion(string? text) => Parse(text) is { } q ? (q.Kind, q.Subject) : null;

    /// <summary>The structured question. Text may carry "; only mine" and "; by person" after the question (a follow-up).</summary>
    public static WorkQuery? Parse(string? text)
    {
        var parts = (text ?? "").Split(';');
        if (ParseBase(parts[0]) is not { } query) return null;
        foreach (var part in parts.Skip(1))
            switch (Normal(part).ToLowerInvariant())
            {
                case "only mine": query = query with { OnlyMine = true }; break;
                case "by person": query = query with { ByPerson = true }; break;
                default: return null;
            }
        return query;
    }

    private static WorkQuery? ParseBase(string? text)
    {
        var q = Normal(text);
        if (q.Length is 0 or > 200) return null;
        // "... in my team" / "for my team" / "across the company": the same as all cards the asker can see (no team concept of its own).
        var scope = Regex.Match(q, @"^(?<base>.+?) (?:in|on|for|across|within) (?:my|our|the) (?:team|teams|company|organi[sz]ation|org)$", RegexOptions.IgnoreCase);
        if (scope.Success)
            return ParseBase(scope.Groups["base"].Value) is { Kind: WorkQuestion.Blocked or WorkQuestion.Overdue or WorkQuestion.EpicsAtRisk or WorkQuestion.NeedsMe } scoped ? scoped : null;
        Match M(string pattern) => Regex.Match(q, "^(?:please )?(?:" + pattern + ")$", RegexOptions.IgnoreCase);
        const string things = "(?:work )?(?:items?|tasks?|tickets?|cards?|work)";
        const string lead = "(?:what(?:'s| is)?|what are|which {0} (?:are|is)|show(?: me)?(?: what(?:'s| is))?|list)(?: currently| the)? ";
        const string when = "(?: (?<when>so far this week|this week|last week|yesterday|today))?";
        if (M(string.Format(lead, things) + $"blocked(?: {things})?(?: right now| now| today)?").Success)
            return new(WorkQuestion.Blocked);
        if (M(string.Format(lead, things) + $"(?:overdue|late)(?: {things})?(?: right now| now| today)?").Success)
            return new(WorkQuestion.Overdue);
        if (M("(?:(?:which|what|show(?: me)?|list)(?: the)? )?epics?(?: (?:are|is))? at risk(?: right now| now| today)?").Success)
            return new(WorkQuestion.EpicsAtRisk);
        if (M($"(?:which|what)(?: {things})? (?:needs?|(?:is|are) waiting (?:on|for)) (?:me|my (?:attention|review))(?: today| now)?").Success)
            return new(WorkQuestion.NeedsMe);
        if (M("who(?:'s| is| are)(?: currently)? working on (?:the )?(?<x>.+?)(?: right now| now| today)?") is { Success: true } on)
            return new(WorkQuestion.WorkingOn, on.Groups["x"].Value);
        if (M("what (?:did|has|have) (?:the )?(?:ai )?agents? (?:do|done|finish(?:ed)?|complet(?:e|ed)|ship(?:ped)?)" + when
              + "(?: and (?:what|how much) (?:did|does|do|was|is) (?:it|that|they|this|those) (?:cost|spend))?") is { Success: true } agents)
            return new(WorkQuestion.AgentsDone, "", WhenOf(agents.Groups["when"].Value) is var aw && aw != WorkWhen.None ? aw : WorkWhen.ThisWeek);
        if (M("what(?:'s| is| am| are) (?<x>.+?) (?:doing|working on)(?: right now| now| today| this week)?") is { Success: true } doing)
            return new(WorkQuestion.Doing, doing.Groups["x"].Value);
        if (M("what (?:did|has|have) (?<x>.+?) (?:finish(?:ed)?|complet(?:e|ed)|ship(?:ped)?|get done|done)" + when) is { Success: true } done)
            return new(WorkQuestion.Finished, done.Groups["x"].Value, WhenOf(done.Groups["when"].Value) is var w && w != WorkWhen.None ? w : WorkWhen.ThisWeek);
        return null;
    }

    private static string WhenWord(WorkWhen when) => when switch
    {
        WorkWhen.Today => "today",
        WorkWhen.Yesterday => "yesterday",
        WorkWhen.LastWeek => "last week",
        _ => "this week",
    };

    /// <summary>The question written out in full, so a follow-up (or a choice) can be asked again and means the same.</summary>
    public static string Canon(WorkQuery q)
    {
        var text = q.Kind switch
        {
            WorkQuestion.Blocked => "what is blocked",
            WorkQuestion.NeedsMe => "which items need me",
            WorkQuestion.Overdue => "what is overdue",
            WorkQuestion.EpicsAtRisk => "which epics are at risk",
            WorkQuestion.WorkingOn => $"who is working on {q.Subject}",
            WorkQuestion.Doing => $"what is {q.Subject} doing",
            WorkQuestion.Finished => $"what did {q.Subject} finish {WhenWord(q.When)}",
            _ => $"what did agents do {WhenWord(q.When)} and what did it cost",
        };
        return text + (q.OnlyMine ? "; only mine" : "") + (q.ByPerson ? "; by person" : "");
    }

    /// <summary>
    /// "Only mine" or "by person" after a work answer: the earlier question with that added, so its filters stay.
    /// Null when the text is not such a follow-up or there is no earlier work question.
    /// </summary>
    public static string? Compose(string? previous, string? followUp)
    {
        var m = FollowUp.Match(Normal(followUp));
        if (!m.Success || Parse(previous) is not { } p) return null;
        return Canon(m.Groups["mine"].Success ? p with { OnlyMine = true } : p with { ByPerson = true });
    }

    private static string ShortName(string name) => Regex.Replace(name, @"\s*\(ai agent\)\s*$", "", RegexOptions.IgnoreCase).Trim();

    private async Task<List<UserDB>> NamedAsync(WorkActor a, string name, CancellationToken ct)
    {
        var wanted = name.Trim().TrimStart('@');
        long? id = null;
        // "Ana Analyst #15": the number picks between people who share a name
        if (Regex.Match(wanted, @"^(.*?)\s*#(\d{1,18})$") is { Success: true } numbered)
            (wanted, id) = (numbered.Groups[1].Value, long.Parse(numbered.Groups[2].Value, CultureInfo.InvariantCulture));
        wanted = ShortName(wanted);
        var all = await Assignable(a.CompanyId).ToListAsync(ct);
        if (id is long only) return all.Where(u => u.Id == only).ToList();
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
        if (Parse(text) is not { } p) return false;
        if (p.Kind is not (WorkQuestion.Doing or WorkQuestion.Finished)) return true;
        var named = Regex.IsMatch(p.Subject, @"^(I|@?\p{Lu}[\p{L}\d_-]*( \p{Lu}[\p{L}\d_-]*)?( #\d+)?)$");
        if (named || !a.CanRead) return named;
        return (await NamedAsync(a, p.Subject, ct)).Count > 0;
    }

    private static string Count(int n) => n == 1 ? "1 item" : $"{n} items";

    // ------------------------------------------------------------------ dates (the asker's time zone)

    private static TimeZoneInfo ZoneOf(string? timeZone)
    {
        if (!string.IsNullOrWhiteSpace(timeZone))
            try { return TimeZoneInfo.FindSystemTimeZoneById(timeZone); }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) { }
        return TimeZoneInfo.Utc;
    }

    private static DateTime LocalMidnightUtc(DateTime localDay, TimeZoneInfo zone)
    {
        var day = DateTime.SpecifyKind(localDay.Date, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(day)) day = day.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(day, zone);
    }

    private static DateTime LocalToday(string? timeZone, DateTime nowUtc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), ZoneOf(timeZone)).Date;

    /// <summary>The UTC range of "today", "yesterday", "this week" or "last week" (Monday to Sunday) where the asker is, and it in words.</summary>
    public static (DateTime From, DateTime? To, string Words) RangeOf(WorkWhen when, string? timeZone, DateTime nowUtc)
    {
        var zone = ZoneOf(timeZone);
        var today = LocalToday(timeZone, nowUtc);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        static string D(DateTime d) => d.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture);
        return when switch
        {
            WorkWhen.Today => (LocalMidnightUtc(today, zone), null, $"today ({D(today)})"),
            WorkWhen.Yesterday => (LocalMidnightUtc(today.AddDays(-1), zone), LocalMidnightUtc(today, zone), $"yesterday ({D(today.AddDays(-1))})"),
            WorkWhen.LastWeek => (LocalMidnightUtc(monday.AddDays(-7), zone), LocalMidnightUtc(monday, zone), $"last week ({D(monday.AddDays(-7))} to {D(monday.AddDays(-1))})"),
            _ => (LocalMidnightUtc(monday, zone), null, $"this week (from {D(monday)})"),
        };
    }

    private IQueryable<WorkItemDb> FinishedBetween(long company, DateTime from, DateTime? to)
    {
        var upper = to ?? DateTime.MaxValue;
        var done = _db.WorkItemEvents.Where(e => e.CompanyId == company && e.Type == "status" && e.NewValue == "Done" && e.AtUtc >= from && e.AtUtc < upper).Select(e => e.ItemId);
        return Items(company).Where(i => i.Status == "Done" && done.Contains(i.Id));
    }

    private async Task<string> ProjectsInWordsAsync(long company, CancellationToken ct)
    {
        var names = await _db.WorkProjects.AsNoTracking().Where(p => p.CompanyId == company).OrderBy(p => p.Name).Select(p => p.Name).ToListAsync(ct);
        if (names.Count == 0) return "no projects yet";
        return names.Count <= 5 ? $"all projects you can see ({string.Join(", ", names)})" : $"all projects you can see ({string.Join(", ", names.Take(5))} and {names.Count - 5} more)";
    }

    /// <returns>Null when the text isn't a question about work.</returns>
    public async Task<WorkAnswer?> AskAsync(WorkActor a, string? text, string? timeZone, CancellationToken ct = default)
    {
        if (Parse(text) is not { } p || !await IsWorkQuestionAsync(a, text, ct)) return null;
        // said plainly, with no titles and no counts
        if (!a.CanRead)
        {
            await AuditAsync(a, "workitem", null, "work.ask", false, p.Kind.ToString(), ct);
            return new WorkAnswer("You have no access to work items.", new(), 0, 0, null);
        }
        var now = DateTime.UtcNow;
        var items = Items(a.CompanyId);
        if (p.OnlyMine) items = items.Where(i => i.AssigneeId == a.UserId);
        const string board = "/workiq/work?project=all";
        var mine = p.OnlyMine ? $"&assignee={a.UserId}" : "";
        var projects = await ProjectsInWordsAsync(a.CompanyId, ct);
        string Said(string what) =>
            $"{what}{(p.OnlyMine ? ", assigned to you" : "")}{(p.ByPerson ? ", grouped by person" : "")}. Projects: {projects}.";
        List<string> Chips(int total, bool people = true) =>
            total == 0 ? new() : new[] { p.OnlyMine ? null : "only mine", p.ByPerson || !people ? null : "by person" }.OfType<string>().ToList();

        switch (p.Kind)
        {
            case WorkQuestion.Blocked:
            {
                var q = await NarrowAsync(a, items.Where(i => i.Status != "Done"), new ItemFilter(Blocked: true), ct);
                var (total, rows) = await TopAsync(q, ct);
                var summary = total == 0 ? "Nothing is blocked." : total == 1 ? "1 item is blocked." : $"{total} items are blocked.";
                return await ByPersonAsync(a, rows, total, summary, board + "&blocked=1" + mine, Said("Cards that are blocked and not Done"), null, Chips(total), ct);
            }
            case WorkQuestion.NeedsMe:
            {
                var (total, rows) = await TopAsync(await NarrowAsync(a, items, new ItemFilter(NeedsMe: true), ct), ct);
                var summary = total == 0 ? "Nothing needs you right now." : total == 1 ? "1 item needs you." : $"{total} items need you.";
                return await ByPersonAsync(a, rows, total, summary, board + "&needsMe=1", Said("Cards that need you: assigned to you, in review and created by you, or blocked waiting on you; not Done"), null, Chips(total, false), ct);
            }
            case WorkQuestion.Overdue:
            {
                var today = DateTime.SpecifyKind(LocalToday(timeZone, now), DateTimeKind.Unspecified);
                var (total, rows) = await TopAsync(items.Where(i => i.Status != "Done" && i.DueDate != null && i.DueDate < today), ct);
                var summary = total == 0 ? "Nothing is overdue." : total == 1 ? "1 item is overdue." : $"{total} items are overdue.";
                return await ByPersonAsync(a, rows, total, summary, board + mine, Said($"Cards with a due date before {today:d MMM yyyy} and not Done"), null, Chips(total), ct);
            }
            case WorkQuestion.AgentsDone:
                return await AgentsDoneAsync(a, p, items, timeZone, now, projects, ct);
            case WorkQuestion.EpicsAtRisk:
                return await EpicsAtRiskAsync(a, p, items, timeZone, now, projects, ct);
            case WorkQuestion.WorkingOn:
            {
                var topic = p.Subject.Trim().Trim('"', '“', '”', '\'');
                var found = await Newest(await MatchingAsync(a, items, topic, ct), ct);
                var active = found.Where(i => i.Status is "InProgress" or "InReview").ToList();
                var link = board + "&q=" + Uri.EscapeDataString(topic);
                var said = Said($"Cards matching “{topic}” (title, description, comments), in progress or in review");
                if (active.Count > 0) return await ByPersonAsync(a, active.Take(AnswerLimit).ToList(), active.Count, $"{Count(active.Count)} matching “{topic}” in progress or in review.", link, said, null, Chips(active.Count), ct);
                if (found.Count == 0) return new WorkAnswer($"Nothing matches “{topic}”.", new(), 0, 0, null, said);
                return await ByPersonAsync(a, found.Take(AnswerLimit).ToList(), found.Count, $"Nobody is working on “{topic}” right now. These are other matches.", link,
                    Said($"Cards matching “{topic}” in any status"), null, Chips(found.Count), ct);
            }
            default:
            {
                var users = await NamedAsync(a, p.Subject, ct);
                if (users.Count == 0) return new WorkAnswer($"No person or AI agent named “{p.Subject}” was found.", new(), 0, 0, null);
                if (users.Count > 1)
                {
                    var alike = users.GroupBy(u => ShortName(u.Name), StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1);
                    var choices = users.Select(u => new WorkChoice(u.Name, Canon(p with { Subject = alike ? $"{ShortName(u.Name)} #{u.Id}" : ShortName(u.Name) }))).ToList();
                    return new WorkAnswer($"More than one matches “{p.Subject}”: {string.Join(", ", users.Select(u => u.Name))}. Which one do you mean?", new(), 0, 0, null, null, null, choices);
                }
                var user = users[0];
                var name = ShortName(user.Name);
                var finished = p.Kind == WorkQuestion.Finished;
                var range = RangeOf(p.When, timeZone, now);
                var q = finished ? FinishedBetween(a.CompanyId, range.From, range.To).Where(i => i.AssigneeId == user.Id)
                    : items.Where(i => i.AssigneeId == user.Id && i.Status != "Done"
                        && (i.Status == "InProgress" || i.Status == "InReview" || _db.WorkItemBlocks.Any(b => b.CompanyId == a.CompanyId && b.ItemId == i.Id)));
                if (p.OnlyMine) q = q.Where(i => i.AssigneeId == a.UserId);
                var (total, shown) = await TopAsync(q, ct);
                var short_ = WhenWord(p.When);
                var summary = finished
                    ? total == 0 ? $"{name} has finished nothing {short_}." : $"{name} finished {Count(total)} {short_}."
                    : total == 0 ? $"{name} has nothing in progress, in review or blocked." : $"{name} has {Count(total)} in progress, in review or blocked.";
                var said = Said(finished ? $"Cards assigned to {name} that moved to Done {range.Words}, in your time zone"
                    : $"Cards assigned to {name} that are in progress, in review or blocked");
                if (p.ByPerson) return await ByPersonAsync(a, shown, total, summary, $"{board}&assignee={user.Id}", said, null, Chips(total), ct);
                var who = new { id = user.Id.ToString(), name = user.Name, kind = user.Kind == "service" ? "agent" : "person" };
                var groups = new List<WorkAnswerGroup>();
                foreach (var (status, title) in new[] { ("InProgress", "In progress"), ("InReview", "In review"), ("Backlog", "Blocked in backlog"), ("Done", "Done") })
                {
                    var set = shown.Where(i => i.Status == status).ToList();
                    if (set.Count > 0) groups.Add(new WorkAnswerGroup(title, who, await ViewsAsync(a, set, ct)));
                }
                return new WorkAnswer(summary, groups, total, total - shown.Count, total == 0 ? null : $"{board}&assignee={user.Id}", said, null, null, Chips(total));
            }
        }
    }

    /// <summary>The exact count, and the newest cards up to the answer limit.</summary>
    private static async Task<(int Total, List<WorkItemDb> Shown)> TopAsync(IQueryable<WorkItemDb> q, CancellationToken ct) =>
        (await q.CountAsync(ct), await q.OrderByDescending(i => i.UpdatedAt).ThenBy(i => i.Id).Take(AnswerLimit).ToListAsync(ct));

    private async Task<WorkAnswer> ByPersonAsync(WorkActor a, List<WorkItemDb> rows, int total, string summary, string link, string filter,
        List<string>? notes, List<string> chips, CancellationToken ct, Dictionary<long, string>? groupNotes = null)
    {
        var shown = rows.Take(AnswerLimit).ToList();
        var people = await PeopleAsync(a.CompanyId, shown.Select(i => i.AssigneeId ?? 0), ct);
        var groups = new List<WorkAnswerGroup>();
        foreach (var set in shown.GroupBy(i => i.AssigneeId ?? 0).OrderBy(g => people.TryGetValue(g.Key, out var n) ? n.Name : "￿"))
            groups.Add(new WorkAnswerGroup(people.TryGetValue(set.Key, out var person) ? person.Name : "Unassigned", Who(people, set.Key), await ViewsAsync(a, set.ToList(), ct), groupNotes?.GetValueOrDefault(set.Key)));
        return new WorkAnswer(summary, groups, total, total - shown.Count, total == 0 ? null : link, filter, notes?.Count > 0 ? notes : null, null, chips.Count > 0 ? chips : null);
    }

    /// <summary>Cards that AI agents moved to Done in the range, per agent, with the cost recorded on them.</summary>
    private async Task<WorkAnswer> AgentsDoneAsync(WorkActor a, WorkQuery p, IQueryable<WorkItemDb> items, string? timeZone, DateTime now, string projects, CancellationToken ct)
    {
        var range = RangeOf(p.When, timeZone, now);
        var services = await Assignable(a.CompanyId).Where(u => u.Kind == "service").Select(u => u.Id).ToListAsync(ct);
        var q = FinishedBetween(a.CompanyId, range.From, range.To).Where(i => i.AssigneeId != null && services.Contains(i.AssigneeId.Value));
        if (p.OnlyMine) q = q.Where(i => i.AssigneeId == a.UserId);
        var all = await q.Select(i => new { i.Id, i.AssigneeId }).ToListAsync(ct);
        var costs = await WorkRecorded.CostsAsync(_db, a.CompanyId, all.Select(i => i.Id).ToList(), ct);
        string Money(decimal v) => "$" + v.ToString("0.00", CultureInfo.InvariantCulture);
        var perAgent = all.GroupBy(i => i.AssigneeId ?? 0).ToDictionary(g => g.Key, g =>
        {
            var priced = g.Count(i => costs.ContainsKey(i.Id));
            return $"{g.Count()} done · {(priced == 0 ? "no cost recorded" : Money(g.Where(i => costs.ContainsKey(i.Id)).Sum(i => costs[i.Id])))}";
        });
        var total = all.Count;
        var word = WhenWord(p.When);
        var summary = total == 0 ? $"AI agents finished nothing {word}." : $"AI agents finished {Count(total)} {word}.";
        var notes = new List<string>();
        if (total > 0)
        {
            var priced = all.Count(i => costs.ContainsKey(i.Id));
            notes.Add($"Recorded cost: {Money(all.Where(i => costs.ContainsKey(i.Id)).Sum(i => costs[i.Id]))} across {priced} of {total} cards."
                      + (total - priced == 0 ? "" : $" {(total - priced == 1 ? "1 card has" : $"{total - priced} cards have")} no cost recorded, so the total may be low."));
        }
        var shown = await q.OrderByDescending(i => i.UpdatedAt).ThenBy(i => i.Id).Take(AnswerLimit).ToListAsync(ct);
        var said = $"Cards assigned to AI agents that moved to Done {range.Words}, in your time zone{(p.OnlyMine ? ", assigned to you" : "")}. Cost is the amount recorded on each card. Projects: {projects}.";
        return await ByPersonAsync(a, shown, total, summary, "/workiq/work?project=all&agents=1", said, notes, p.OnlyMine ? new() : new() { "only mine" }, ct, perAgent);
    }

    /// <summary>Open epics with an open child card that is blocked or overdue, and those cards.</summary>
    private async Task<WorkAnswer> EpicsAtRiskAsync(WorkActor a, WorkQuery p, IQueryable<WorkItemDb> items, string? timeZone, DateTime now, string projects, CancellationToken ct)
    {
        var co = a.CompanyId;
        var today = DateTime.SpecifyKind(LocalToday(timeZone, now), DateTimeKind.Unspecified);
        var epics = await Items(co).Where(i => i.Type == "Epic" && i.Status != "Done").ToListAsync(ct);
        var epicIds = epics.Select(e => e.Id).ToList();
        var links = await _db.WorkItemEpics.AsNoTracking().Where(m => m.CompanyId == co && epicIds.Contains(m.EpicId)).ToListAsync(ct);
        var childIds = links.Select(m => m.ItemId).Distinct().ToList();
        var kids = (await items.Where(i => childIds.Contains(i.Id) && i.Status != "Done").ToListAsync(ct)).ToDictionary(i => i.Id);
        var blocked = (await _db.WorkItemBlocks.AsNoTracking().Where(b => b.CompanyId == co && childIds.Contains(b.ItemId)).Select(b => b.ItemId).ToListAsync(ct)).ToHashSet();
        var risky = new List<(WorkItemDb Epic, List<WorkItemDb> Blocked, List<WorkItemDb> Overdue)>();
        foreach (var epic in epics)
        {
            var children = links.Where(m => m.EpicId == epic.Id && kids.ContainsKey(m.ItemId)).Select(m => kids[m.ItemId]).ToList();
            var stuck = children.Where(c => blocked.Contains(c.Id)).ToList();
            var late = children.Where(c => c.DueDate != null && c.DueDate < today).ToList();
            if (stuck.Count + late.Count > 0) risky.Add((epic, stuck, late));
        }
        risky = risky.OrderByDescending(r => r.Blocked.Count + r.Overdue.Count).ThenBy(r => r.Epic.Id).ToList();
        var keys = await _db.WorkProjects.AsNoTracking().Where(x => x.CompanyId == co).ToDictionaryAsync(x => x.Id, x => x.Key, ct);
        var shown = risky.Take(AnswerLimit).ToList();
        var groups = new List<WorkAnswerGroup>();
        foreach (var r in shown)
        {
            var cards = r.Blocked.Concat(r.Overdue).DistinctBy(c => c.Id).OrderByDescending(c => c.UpdatedAt).ThenBy(c => c.Id).ToList();
            var note = string.Join(" · ", new[] { r.Blocked.Count > 0 ? $"{r.Blocked.Count} blocked" : null, r.Overdue.Count > 0 ? $"{r.Overdue.Count} overdue" : null }.OfType<string>());
            groups.Add(new WorkAnswerGroup($"{keys.GetValueOrDefault(r.Epic.ProjectId)}-{r.Epic.Number} {r.Epic.Title}", null, await ViewsAsync(a, cards, ct), note));
        }
        const string rule = "An epic is at risk when one of its open child cards is blocked or overdue.";
        var summary = risky.Count == 0 ? $"No epic is at risk. {rule}" : $"{(risky.Count == 1 ? "1 epic is" : $"{risky.Count} epics are")} at risk. {rule}";
        var said = $"Open epics with at least one open child card that is blocked or due before {today:d MMM yyyy}{(p.OnlyMine ? ", counting only child cards assigned to you" : "")}. Projects: {projects}.";
        return new WorkAnswer(summary, groups, risky.Count, risky.Count - shown.Count, risky.Count == 0 ? null : "/workiq/work?project=all", said, null, null,
            risky.Count == 0 || p.OnlyMine ? null : new() { "only mine" });
    }
}
