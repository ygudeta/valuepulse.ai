using System.Text.Json;
using System.Text.Json.Nodes;

namespace ValuePulse.Backend.API.Services.WorkTracker;

/// <summary>The MCP tools of the work tracker: the same service as REST, so the same rules, history and audit.</summary>
public static class WorkMcpTools
{
    public static readonly string[] Names = { "create_work_item", "update_work_item", "comment_work_item", "list_work_items" };

    private static (string, string, string, bool) P(string name, string type, string description, bool required = false) => (name, type, description, required);

    private static readonly (string, string, string, bool)[] Fields =
    {
        P("description", "string", "Plain-text description"), P("type", "string", "Task, Bug, Feature, Chore or Epic"),
        P("epic", "string", "Key or id of an epic in the same project (\"0\" takes the item out of its epic)"),
        P("status", "string", "Backlog, InProgress, InReview or Done"), P("priority", "string", "Low, Medium, High or Urgent"),
        P("assignee", "string", "\"me\", or the user id of a person or AI agent (\"0\" unassigns)"),
        P("labels", "array", "Labels (strings); replaces the item's labels"), P("due_date", "string", "YYYY-MM-DD"),
        P("add_links", "array", "Links to add: {kind: PullRequest|Commit|Evidence (with url, https) or CollabThread|WorkDocument (with targetId), title}"),
        P("cost_usd", "number", "Recorded cost of the item in US dollars, zero or more (\"\" clears it)"),
        P("start_date", "string", "YYYY-MM-DD, on or before the due date (\"\" clears it)"), P("effort_hours", "number", "Effort in hours, 0 to 1000 (\"\" clears it)"),
        P("repeat", "string", "None, Daily, Weekly or Monthly (needs a due date)"), P("parent", "string", "Key or id of the parent item, for a subtask (\"0\" makes it a top item)"),
        P("story_points", "number", "Story points: 0, 1, 2, 3, 5, 8, 13 or 21 (\"\" clears them; any other value is refused)"),
        P("merged", "array", "Merge dates of pull request links already on the item: {url or linkId, date: YYYY-MM-DD, or \"\" to clear it}"),
    };

    public static (string Name, string Description, (string, string, string, bool)[] Props)[] Definitions => new[]
    {
        ("create_work_item", "Create a work item in the work tracker. You are recorded as its creator.",
            new[] { P("project", "string", "Project key (for example AIF) or id", true), P("title", "string", "Short title", true) }.Concat(Fields).ToArray()),
        ("update_work_item", "Keep a work item current (status, links and so on). Agents can change items they created or are assigned.",
            new[] { P("item", "string", "Item key (for example AIF-3) or id", true), P("title", "string", "New title"),
                P("blocked_reason", "string", "Mark it blocked with this reason (up to 200 characters); \"\" unblocks it"),
                P("unblocker", "string", "With blocked_reason: user id of the person or AI agent who can unblock it") }.Concat(Fields).ToArray()),
        ("comment_work_item", "Add a comment to a work item.",
            new[] { P("item", "string", "Item key or id", true), P("text", "string", "Plain text, up to 4,000 characters", true) }),
        ("list_work_items", "Work items, filtered by project, status and assignee.",
            new[] { P("project", "string", "Project key or id"), P("status", "string", "Backlog, InProgress, InReview or Done"),
                P("assignee", "string", "\"me\" or a user id"), P("page", "integer", "Page of 100, from 1") }),
    };

    /// <summary>The report and release tools (A31), listed after the tracker's own four.</summary>
    public static (string Name, string Description, (string, string, string, bool)[] Props)[] ReportDefinitions => new[]
    {
        ("work_sprint_report", "Burndown of a sprint: remaining points per day against the ideal, scope changes, from item history. Read only.",
            new[] { P("sprint", "string", "Sprint id", true) }),
        ("work_velocity_report", "Committed and completed points of the last 6 completed sprints of a project. Read only.",
            new[] { P("project", "string", "Project key or id", true) }),
        ("work_releases", "Releases of a project with progress, or one release with its items, blocked items and history. Read only.",
            new[] { P("project", "string", "Project key or id (for the list)"), P("release", "string", "Release id (for one release)") }),
        ("work_release_change", "Create, edit, add items to, mark Released, reopen, delete or draft notes for a release. A lead's decision: refused for AI agents.",
            new[] { P("action", "string", "create, update, add_items, remove_items, released, reopen, delete or draft_notes", true), P("project", "string", "Project key or id (create)"),
                P("release", "string", "Release id (all but create)"), P("name", "string", "Release name"), P("description", "string", "Description"),
                P("target_date", "string", "YYYY-MM-DD"), P("items", "array", "Item keys or ids (add_items, remove_items)") }),
    };

    public static readonly string[] ReleaseNames = { "work_sprint_report", "work_velocity_report", "work_releases", "work_release_change" };

    /// <summary>The call's arguments for the audit log, without free text.</summary>
    public static string AuditArguments(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object) return "";
        var keep = new JsonObject();
        foreach (var p in args.EnumerateObject())
            if (p.Name is "project" or "item" or "status" or "priority" or "type" or "assignee" or "page" or "epic" or "unblocker" && Readable(p.Value)) keep[p.Name] = JsonNode.Parse(p.Value.GetRawText());
            else keep[p.Name] = "…";
        return keep.ToJsonString();
    }

    /// <summary>False for a string holding half a character (a lone surrogate), which can't be read or written back.</summary>
    private static bool Readable(JsonElement v)
    {
        try { if (v.ValueKind == JsonValueKind.String) v.GetString(); return true; }
        catch (InvalidOperationException) { return false; }
    }

    public static async Task<object> CallAsync(WorkTrackerService work, WorkActor actor, string name, JsonElement args, CancellationToken ct,
        ValuePulse.Backend.API.Services.Wiki.WikiService? wiki = null)
    {
        try { return await DispatchAsync(work, actor, name, args, ct, wiki); }
        catch (Exception e) when (WorkTrackerException.From(e) != null) { throw work.Refuse(e); }
    }

    private static async Task<object> DispatchAsync(WorkTrackerService work, WorkActor actor, string name, JsonElement args, CancellationToken ct,
        ValuePulse.Backend.API.Services.Wiki.WikiService? wiki)
    {
        bool Has(string k, out JsonElement v)
        {
            v = default;
            return args.ValueKind == JsonValueKind.Object && args.TryGetProperty(k, out v) && v.ValueKind != JsonValueKind.Null;
        }
        string? S(string k) => !Has(k, out var v) ? null
            : !Readable(v) ? throw new WorkTrackerException(400, $"{k} holds text that can't be read.")
            : v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
        long? Assignee()
        {
            var s = S("assignee");
            if (s == null) return null;
            if (s.Equals("me", StringComparison.OrdinalIgnoreCase)) return actor.UserId;
            return long.TryParse(s, out var id) ? id : throw new WorkTrackerException(400, "assignee is \"me\" or a user id.");
        }
        List<T>? Many<T>(string k)
        {
            if (!Has(k, out var v)) return null;
            try { return v.Deserialize<List<T>>(new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
            catch (Exception e) when (e is JsonException or InvalidOperationException) { throw new WorkTrackerException(400, $"{k} must be an array."); }
        }
        async Task<long?> Epic() => S("epic") is not { Length: > 0 } e ? null : e == "0" ? 0 : await work.ResolveItemAsync(actor, e, ct);
        async Task<long?> Parent() => S("parent") is not { Length: > 0 } e ? null : e == "0" ? 0 : await work.ResolveItemAsync(actor, e, ct);
        decimal? Number(string k) => S(k) is not { Length: > 0 } c ? null
            : decimal.TryParse(c, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n
            : throw new WorkTrackerException(400, $"{k} is a number.");
        decimal? Cost() => S("cost_usd") is not { Length: > 0 } c ? null
            : decimal.TryParse(c, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var amount) ? amount
            : throw new WorkTrackerException(400, "cost_usd is a number.");
        async Task<ItemInput> Input(long? projectId) => new(projectId, S("title"), S("description"), S("type"), S("status"), S("priority"),
            Assignee(), Many<string>("labels"), S("due_date"), null, Many<LinkInput>("add_links"),
            Cost(), S("cost_usd") == "", Many<MergeInput>("merged"), await Epic(),
            S("start_date"), Number("effort_hours"), S("effort_hours") == "", S("repeat"), await Parent(),
            Points: Number("story_points"), ClearPoints: S("story_points") == "" ? true : null);

        switch (name)
        {
            case "create_work_item":
                return await work.CreateAsync(actor, await Input(await work.ResolveProjectAsync(actor, S("project"), ct)), ct);
            case "update_work_item":
                var target = await work.ResolveItemAsync(actor, S("item"), ct);
                long? unblocker = S("unblocker") is not { Length: > 0 } u ? null
                    : long.TryParse(u, out var uid) ? uid : throw new WorkTrackerException(400, "unblocker is a user id.");
                // only the blocked state: no "saved with no changes" line in the history
                var onlyBlock = args.EnumerateObject().All(p => p.Name is "item" or "blocked_reason" or "unblocker") && S("blocked_reason") != null;
                var updated = onlyBlock ? null! : await work.UpdateAsync(actor, target, await Input(null), ct);
                return S("blocked_reason") switch
                {
                    null => updated,
                    "" => await work.UnblockAsync(actor, target, ct),
                    var reason => await work.BlockAsync(actor, target, new BlockInput(reason, unblocker), ct),
                };
            case "comment_work_item":
                return await work.CommentAsync(actor, await work.ResolveItemAsync(actor, S("item"), ct), S("text"), ct);
            case "list_work_items":
                long? project = S("project") is { Length: > 0 } p ? await work.ResolveProjectAsync(actor, p, ct) : null;
                return await work.ListAsync(actor, new ItemFilter(project, S("status"), Assignee(), Page: int.TryParse(S("page"), out var page) ? page : 1), ct);
            case "work_sprint_report":
                return await work.BurndownAsync(actor, long.TryParse(S("sprint"), out var sprintId) ? sprintId : throw new WorkTrackerException(400, "sprint is a sprint id."), ct);
            case "work_velocity_report":
                return await work.VelocityAsync(actor, await work.ResolveProjectAsync(actor, S("project"), ct), ct);
            case "work_releases":
                if (S("release") is { Length: > 0 } one)
                    return await work.ReleaseAsync(actor, long.TryParse(one, out var oneId) ? oneId : throw new WorkTrackerException(400, "release is a release id."), ct);
                return await work.ReleasesAsync(actor, await work.ResolveProjectAsync(actor, S("project"), ct), ct);
            case "work_release_change":
            {
                long ReleaseId() => long.TryParse(S("release"), out var rid) ? rid : throw new WorkTrackerException(400, "release is a release id.");
                async Task<ReleaseItemsInput> Picked()
                {
                    var ids = new List<long>();
                    foreach (var k in Many<string>("items") ?? new()) ids.Add(await work.ResolveItemAsync(actor, k, ct));
                    return new ReleaseItemsInput(ids);
                }
                await work.RequireReleaseWriteAsync(actor, "release.mcp", ct);
                var fields = new ReleaseInput(S("name"), S("description"), S("target_date"), null);
                return S("action")?.Trim().ToLowerInvariant() switch
                {
                    "create" => await work.CreateReleaseAsync(actor, await work.ResolveProjectAsync(actor, S("project"), ct), fields, ct),
                    "update" => await work.UpdateReleaseAsync(actor, ReleaseId(), fields, ct),
                    "add_items" => await work.AddReleaseItemsAsync(actor, ReleaseId(), await Picked(), ct),
                    "remove_items" => await work.RemoveReleaseItemsAsync(actor, ReleaseId(), await Picked(), ct),
                    "released" => await work.MarkReleasedAsync(actor, ReleaseId(), new ReleaseDoneInput(null, null, null, null), ct),
                    "reopen" => await work.ReopenReleaseAsync(actor, ReleaseId(), ct),
                    "delete" => await work.DeleteReleaseAsync(actor, ReleaseId(), ct),
                    "draft_notes" => await work.DraftReleaseNotesAsync(actor, ReleaseId(), wiki ?? throw new WorkTrackerException(503, "The wiki is not available."), ct),
                    _ => throw new WorkTrackerException(400, "action is create, update, add_items, remove_items, released, reopen, delete or draft_notes."),
                };
            }
            default:
                throw new WorkTrackerException(400, $"Unknown tool: {name}");
        }
    }
}
