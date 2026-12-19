using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>An event in plain words ("Posted a message in #ai-factory"), shared by the Audit log and an agent's Activity.</summary>
public static class AuditSentence
{
    private static readonly Dictionary<string, string> Nouns = new()
    {
        ["channel"] = "channel", ["message"] = "message", ["meeting"] = "meeting", ["recording"] = "recording", ["mail"] = "email",
        ["file"] = "file", ["wikipage"] = "wiki page", ["wikispace"] = "wiki space", ["bi_board"] = "board", ["explorer"] = "saved query",
        ["workiq_file"] = "file", ["decisioniq_scenario"] = "scenario",
        ["connection"] = "connection", ["repository"] = "table", ["integrations"] = "integration", ["product"] = "product", ["ontologyaction"] = "ontology action", ["pulseiq"] = "PulseIQ item",
    };

    private static readonly (string Prefix, string Verb)[] Verbs =
    {
        ("delete", "Deleted"), ("remove", "Removed"), ("archive", "Archived"), ("revoke", "Removed access to"), ("share", "Shared"),
        ("grant", "Shared"), ("access", "Changed who can open"), ("setaccess", "Changed who can open"), ("new", "Created"), ("create", "Created"),
        ("add", "Added to"), ("upload", "Uploaded to"), ("edit", "Changed"), ("save", "Saved"), ("update", "Changed"), ("set", "Changed"),
        ("put", "Changed"), ("patch", "Changed"), ("rename", "Renamed"), ("move", "Moved"), ("restore", "Restored"),
        ("run", "Ran"), ("request", "Requested"), ("approve", "Approved"), ("reject", "Rejected"), ("undo", "Undid"), ("cancel", "Cancelled"),
    };

    public static string Of(string action, string kind, string? name, string resourceId)
    {
        kind = kind.ToLowerInvariant();
        var named = string.IsNullOrWhiteSpace(name) ? null : name;
        var quoted = named == null ? "" : $" “{named}”";
        var method = action[(action.IndexOf('.') + 1)..];
        var m = method.ToLowerInvariant();

        if (action == "memory.recall") return "Recalled agent memory for a task";
        if (action == "memory.list") return "Viewed an agent's memory notes";
        if (action == "memory.receipts") return "Viewed an agent's memory read receipts";
        if (action.StartsWith("memory.", StringComparison.Ordinal) && kind == "memory")
            return (m switch
            {
                "create" => "Saved", "read" => "Read", "update" => "Edited", "delete" => "Deleted", "restore" => "Restored",
                "confirm" => "Confirmed", "suggest" => "Suggested a change to", "accept" => "Accepted a suggestion on", _ => "Dismissed a suggestion on",
            }) + " the agent memory" + (named == null ? $" {resourceId}" : quoted);
        if (kind == "codemap" && action.StartsWith("codemap.", StringComparison.Ordinal))
            return (m switch
            {
                "connect" => "Connected", "read" => "Opened", "refresh" => "Refreshed", "share" => "Changed who can see", "delete" => "Removed",
                "accept" => "Accepted a page update in", _ => "Dismissed a page update in",
            }) + $" code map {resourceId}";
        if (action == "decisioniq.propose") return "Proposed a DecisionIQ scenario from a plain-words request";
        if (action == "query.run") return $"Ran a query on {named ?? "a connection"}";
        if (action.StartsWith("mcp.", StringComparison.Ordinal) && kind == "mcp") return $"Used the MCP tool {method}";
        if (action == "chat.ask" || action == "search.PerformSearch") return "Asked PulseIQ a question";
        if (action == "sp.token") return "Signed in";
        if (kind == "command_line")
            return (action switch { "cli.command" => "Ran a command", "cli.edit" => "Changed a file", "cli.read" => "Read a file", "cli.web" => "Opened the web", _ => "Used a tool" })
                + " on the command line" + (resourceId is "-" or "" ? "" : $" for {resourceId}");
        if (action.StartsWith("collab.") && m.Contains("post") && kind == "channel") return $"Posted a message in {(named == null ? "a channel" : "#" + named)}";
        if (action.StartsWith("workiq.") && m is "newfile" or "upload") return $"Created the file{quoted}";

        // a message's name is its channel's
        if (kind == "message" && named != null)
            return $"{(m.StartsWith("delete") ? "Deleted" : m.StartsWith("edit") ? "Changed" : m.StartsWith("react") ? "Reacted to" : m.StartsWith("pin") ? "Pinned or unpinned" : "Acted on")} a message in #{named}";
        var noun = Nouns.TryGetValue(kind, out var n) ? n : kind;
        var verb = Verbs.FirstOrDefault(v => m.StartsWith(v.Prefix, StringComparison.Ordinal)).Verb;
        var article = "aeiou".Contains(noun[0]) ? "an" : "a";
        var what = named != null ? $"the {noun}{quoted}" : $"{article} {noun}";
        // a share an outside AI client asked for: the later steps decide the sharing, they don't create anything
        var sharing = action.StartsWith("mcp.create_", StringComparison.Ordinal)
            ? action[(action.LastIndexOf('.') + 1)..] switch { "pending" => "Asked to share", "approved" => "Approved sharing", "rejected" => "Rejected sharing", _ => null }
            : null;
        if (sharing != null) return $"{sharing} {what}";
        // a step of a data access request: what was created, approved or rejected is the request, not the product
        var request = action switch
        {
            "request.create" => "Requested access to",
            "request.withdraw" => "Withdrew an access request for",
            "request.approve" => "Approved an access request for",
            "request.reject" => "Rejected an access request for",
            _ => null,
        };
        if (request != null) return $"{request} {what}";
        if (m.Contains("query")) return $"Ran a query on {what}";
        if (verb != null) return $"{verb} {what}";
        var words = Regex.Replace(method, "(?<=[a-z])(?=[A-Z])|[._]", " ").ToLowerInvariant();
        return $"{char.ToUpperInvariant(words[0])}{words[1..]}: {what}";
    }
}
