using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ValuePulse.Backend.API.Services.Connectors;

/// <summary>
/// Built-in adapters for Google Workspace and Microsoft 365. They expose MCP-style tools (name, description, JSON
/// schema) so the connector agent treats them exactly like a remote MCP server. All tools are read-only.
/// </summary>
public static class BuiltInConnectors
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };

    private static JsonNode Schema(params (string Name, string Type, string Description, bool Required)[] props)
    {
        var p = new JsonObject();
        foreach (var x in props) p[x.Name] = new JsonObject { ["type"] = x.Type, ["description"] = x.Description };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = p,
            ["required"] = new JsonArray(props.Where(x => x.Required).Select(x => (JsonNode)x.Name).ToArray()),
        };
    }

    public static List<ConnectorTool> Tools(string provider) => provider switch
    {
        "gmail" => new()
        {
            new() { Name = "search_email", Description = "Search the person's Gmail with Gmail search syntax (from:, subject:, after:2025/01/01, has:attachment, words). Returns id, date, from, subject and snippet.", InputSchema = Schema(("query", "string", "Gmail search query", true), ("max", "integer", "at most this many (default 10)", false)) },
            new() { Name = "read_email", Description = "Read one email's full text by id (from search_email).", InputSchema = Schema(("id", "string", "message id", true)) },
        },
        "google-drive" => new()
        {
            new() { Name = "search_files", Description = "Search the person's Google Drive by words in the name or content. Returns id, name, type, owner, modified date and link.", InputSchema = Schema(("query", "string", "words to find", true), ("max", "integer", "at most this many (default 10)", false)) },
            new() { Name = "read_file", Description = "Read a Drive file's text by id: Google Docs and Slides as text, Sheets as CSV, plain-text files as they are.", InputSchema = Schema(("id", "string", "file id", true)) },
        },
        "google-docs" => new()
        {
            new() { Name = "search_docs", Description = "Find the person's Google Docs by words in the name or text. Returns id, name, owner, modified date and link.", InputSchema = Schema(("query", "string", "words to find", true), ("max", "integer", "at most this many (default 10)", false)) },
            new() { Name = "read_doc", Description = "Read a Google Doc's text by id.", InputSchema = Schema(("id", "string", "document id", true)) },
            new() { Name = "create_doc", Description = "WRITES: create a new Google Doc in the person's Drive from markdown (# headings, - bullets, **bold**, tables). Only when the person asks for a doc. Returns its link.", InputSchema = Schema(("title", "string", "document title", true), ("markdown", "string", "the document's content", true)) },
            new() { Name = "append_to_doc", Description = "WRITES: add text at the end of an existing Google Doc. Only when the person asks to add to that doc.", InputSchema = Schema(("id", "string", "document id", true), ("text", "string", "text to add", true)) },
        },
        "google-sheets" => new()
        {
            new() { Name = "search_sheets", Description = "Find the person's Google Sheets by words in the name or content. Returns id, name, owner, modified date and link.", InputSchema = Schema(("query", "string", "words to find", true), ("max", "integer", "at most this many (default 10)", false)) },
            new() { Name = "read_sheet", Description = "Read cell values from a Google Sheet by id; range in A1 notation (e.g. 'Sheet1!A1:F50'), default the first sheet.", InputSchema = Schema(("id", "string", "spreadsheet id", true), ("range", "string", "A1 range", false)) },
            new() { Name = "create_sheet", Description = "WRITES: create a new Google Sheet with rows of values (first row = headers). Only when the person asks for a spreadsheet. Returns its link.", InputSchema = Schema(("title", "string", "spreadsheet title", true), ("rows", "array", "rows, each an array of cell values", true)) },
            new() { Name = "append_rows", Description = "WRITES: add rows to the end of a sheet in an existing Google Sheet. Only when the person asks to add to that sheet.", InputSchema = Schema(("id", "string", "spreadsheet id", true), ("rows", "array", "rows, each an array of cell values", true), ("sheet", "string", "sheet name (default the first)", false)) },
        },
        "google-calendar" => new()
        {
            new() { Name = "list_events", Description = "List events in the person's primary Google Calendar between two times (ISO 8601), optionally matching words.", InputSchema = Schema(("time_min", "string", "start, ISO 8601 (default now)", false), ("time_max", "string", "end, ISO 8601 (default 14 days later)", false), ("query", "string", "words to match", false)) },
        },
        "sharepoint" => new()
        {
            new() { Name = "search_files", Description = "Search the person's OneDrive and SharePoint files. Returns id, name, modified date and link.", InputSchema = Schema(("query", "string", "words to find", true)) },
            new() { Name = "read_file", Description = "Read a OneDrive/SharePoint text file (txt, csv, md, json) by id.", InputSchema = Schema(("id", "string", "drive item id", true)) },
            new() { Name = "list_sites", Description = "List SharePoint sites the person can open (name, id, link), optionally matching words.", InputSchema = Schema(("query", "string", "words in the site name (optional)", false)) },
            new() { Name = "create_doc", Description = "WRITES: create a Word document from markdown (# headings, - bullets, **bold**, tables) in the person's OneDrive, or in a SharePoint site's Documents library when site is given. Only when the person asks for a document. Returns its link.", InputSchema = Schema(("title", "string", "document title", true), ("markdown", "string", "the document's content", true), ("site", "string", "SharePoint site name or id (optional; default OneDrive)", false), ("folder", "string", "folder path (optional; default PulseIQ)", false)) },
        },
        "teams" => new()
        {
            new() { Name = "list_chats", Description = "The person's recent Teams chats (1:1, group, meeting): id, topic or members, last message time, who sent it and a preview.", InputSchema = Schema(("max", "integer", "at most this many (default 20)", false)) },
            new() { Name = "read_chat", Description = "Read the latest messages of one Teams chat by id (newest first): time, sender, text, link.", InputSchema = Schema(("chat_id", "string", "chat id", true), ("max", "integer", "at most this many (default 20)", false)) },
            new() { Name = "list_teams", Description = "The teams the person is a member of, with each team's channels (team id, channel id, names).", InputSchema = Schema() },
            new() { Name = "read_channel", Description = "Read the latest messages of a team channel (newest first): time, sender, text, reply count, link.", InputSchema = Schema(("team_id", "string", "team id", true), ("channel_id", "string", "channel id", true), ("max", "integer", "at most this many (default 20)", false)) },
            new() { Name = "send_chat_message", Description = "WRITES: post a message in a Teams chat. Only when the person explicitly asks to send that message.", InputSchema = Schema(("chat_id", "string", "chat id", true), ("text", "string", "the message", true)) },
            new() { Name = "post_channel_message", Description = "WRITES: post a message in a team channel. Only when the person explicitly asks to post it.", InputSchema = Schema(("team_id", "string", "team id", true), ("channel_id", "string", "channel id", true), ("text", "string", "the message", true)) },
        },
        "microsoft-365" => new()
        {
            new() { Name = "list_unread", Description = "The person's unread Outlook inbox email from the last few days (newest first): id, date, from, subject, preview, link.", InputSchema = Schema(("days", "integer", "how many days back (default 3)", false), ("max", "integer", "at most this many (default 15)", false)) },
            new() { Name = "draft_reply", Description = "WRITES: save a reply to an Outlook email in the person's Drafts folder (never sent). Only when the person asks for a reply or draft.", InputSchema = Schema(("id", "string", "message id to reply to", true), ("text", "string", "the reply", true), ("reply_all", "boolean", "reply to everyone (default false)", false)) },
            new() { Name = "search_email", Description = "Search the person's Outlook mail. Returns id, date, from, subject and preview.", InputSchema = Schema(("query", "string", "words to find", true), ("max", "integer", "at most this many (default 10)", false)) },
            new() { Name = "read_email", Description = "Read one Outlook email's text by id.", InputSchema = Schema(("id", "string", "message id", true)) },
            new() { Name = "search_files", Description = "Search the person's OneDrive and SharePoint files they can open. Returns id, name, modified date and link.", InputSchema = Schema(("query", "string", "words to find", true)) },
            new() { Name = "read_file", Description = "Read a OneDrive text file (txt, csv, md, json) by id.", InputSchema = Schema(("id", "string", "drive item id", true)) },
            new() { Name = "list_events", Description = "List the person's Outlook calendar events between two times (ISO 8601).", InputSchema = Schema(("time_min", "string", "start, ISO 8601 (default now)", false), ("time_max", "string", "end, ISO 8601 (default 14 days later)", false)) },
        },
        _ => new(),
    };

    public static async Task<string> CallAsync(string provider, string tool, JsonObject args, string token, CancellationToken ct)
    {
        string S(string k, string d = "") => args[k]?.ToString() ?? d;
        int N(string k, int d) => int.TryParse(args[k]?.ToString(), out var v) ? Math.Clamp(v, 1, 25) : d;
        return (provider, tool) switch
        {
            ("gmail", "search_email") => await GmailSearchAsync(token, S("query"), N("max", 10), ct),
            ("gmail", "read_email") => await GmailReadAsync(token, S("id"), ct),
            ("google-drive", "search_files") => await DriveSearchAsync(token, S("query"), N("max", 10), ct),
            ("google-drive", "read_file") => await DriveReadAsync(token, S("id"), ct),
            ("google-docs", "search_docs") => await DriveSearchAsync(token, S("query"), N("max", 10), ct, "application/vnd.google-apps.document"),
            ("google-docs", "read_doc") => await DriveReadAsync(token, S("id"), ct),
            ("google-docs", "create_doc") => await DocCreateAsync(token, S("title", "Untitled"), S("markdown"), ct),
            ("google-docs", "append_to_doc") => await DocAppendAsync(token, S("id"), S("text"), ct),
            ("google-sheets", "search_sheets") => await DriveSearchAsync(token, S("query"), N("max", 10), ct, "application/vnd.google-apps.spreadsheet"),
            ("google-sheets", "read_sheet") => await SheetReadAsync(token, S("id"), S("range"), ct),
            ("google-sheets", "create_sheet") => await SheetCreateAsync(token, S("title", "Untitled"), args["rows"] as JsonArray, ct),
            ("google-sheets", "append_rows") => await SheetAppendAsync(token, S("id"), args["rows"] as JsonArray, S("sheet"), ct),
            ("google-calendar", "list_events") => await GoogleEventsAsync(token, S("time_min"), S("time_max"), S("query"), ct),
            ("sharepoint", "search_files") => await GraphFilesAsync(token, S("query"), ct),
            ("sharepoint", "read_file") => await GraphFileReadAsync(token, S("id"), ct),
            ("sharepoint", "list_sites") => await SitesTextAsync(token, S("query"), ct),
            ("sharepoint", "create_doc") => await MsDocCreateAsync(token, S("title", "Untitled"), S("markdown"), S("site"), S("folder"), ct),
            ("teams", "list_chats") => await TeamsChatsAsync(token, N("max", 20), ct),
            ("teams", "read_chat") => await TeamsMessagesAsync(token, $"/chats/{Uri.EscapeDataString(S("chat_id"))}/messages", N("max", 20), ct),
            ("teams", "list_teams") => await TeamsTeamsAsync(token, ct),
            ("teams", "read_channel") => await TeamsMessagesAsync(token, $"/teams/{Uri.EscapeDataString(S("team_id"))}/channels/{Uri.EscapeDataString(S("channel_id"))}/messages", N("max", 20), ct),
            ("teams", "send_chat_message") => await TeamsSendAsync(token, $"/chats/{Uri.EscapeDataString(S("chat_id"))}/messages", S("text"), ct),
            ("teams", "post_channel_message") => await TeamsSendAsync(token, $"/teams/{Uri.EscapeDataString(S("team_id"))}/channels/{Uri.EscapeDataString(S("channel_id"))}/messages", S("text"), ct),
            ("microsoft-365", "list_unread") => await OutlookUnreadAsync(token, N("days", 3), N("max", 15), ct),
            ("microsoft-365", "draft_reply") => await OutlookDraftAsync(token, S("id"), S("text"), args["reply_all"]?.ToString() == "true", ct),
            ("microsoft-365", "search_email") => await GraphMailSearchAsync(token, S("query"), N("max", 10), ct),
            ("microsoft-365", "read_email") => await GraphMailReadAsync(token, S("id"), ct),
            ("microsoft-365", "search_files") => await GraphFilesAsync(token, S("query"), ct),
            ("microsoft-365", "read_file") => await GraphFileReadAsync(token, S("id"), ct),
            ("microsoft-365", "list_events") => await GraphEventsAsync(token, S("time_min"), S("time_max"), ct),
            _ => $"TOOL ERROR: unknown tool {tool}",
        };
    }

    private static async Task<JsonNode?> GetAsync(string url, string token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await Http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{(int)res.StatusCode}: {Clip(body, 240)}");
        return JsonNode.Parse(body);
    }

    private static async Task<string> GetTextAsync(string url, string token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await Http.SendAsync(req, ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{(int)res.StatusCode}: {Clip(body, 240)}");
        return body;
    }

    public static string Clip(string? s, int n) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s : s[..n] + "…";
    private static string Plain(string? html) =>
        Regex.Replace(WebUtilityDecode(Regex.Replace(Regex.Replace(html ?? "", @"<(script|style)[\s\S]*?</\1>", " ", RegexOptions.IgnoreCase), "<[^>]+>", " ")), @"\s+", " ").Trim();
    private static string WebUtilityDecode(string s) => System.Net.WebUtility.HtmlDecode(s);
    private static string Range(string min, string max, out string to)
    {
        var from = DateTime.TryParse(min, out var a) ? a.ToUniversalTime() : DateTime.UtcNow;
        var end = DateTime.TryParse(max, out var b) ? b.ToUniversalTime() : from.AddDays(14);
        to = end.ToString("o");
        return from.ToString("o");
    }

    // ---- Gmail
    private static async Task<string> GmailSearchAsync(string token, string q, int max, CancellationToken ct)
    {
        var list = await GetAsync($"https://gmail.googleapis.com/gmail/v1/users/me/messages?maxResults={max}&q={Uri.EscapeDataString(q)}", token, ct);
        var ids = list?["messages"]?.AsArray().Select(m => m?["id"]?.ToString()).Where(x => x != null).ToList() ?? new();
        if (ids.Count == 0) return "No emails match.";
        // the details of each message, fetched in parallel (a slow message doesn't hold up the rest)
        using var gate = new SemaphoreSlim(8);
        var lines = await Task.WhenAll(ids.Select(async id =>
        {
            await gate.WaitAsync(ct);
            try
            {
                var m = await GetAsync($"https://gmail.googleapis.com/gmail/v1/users/me/messages/{id}?format=metadata&metadataHeaders=Subject&metadataHeaders=From&metadataHeaders=Date", token, ct);
                string H(string n) => m?["payload"]?["headers"]?.AsArray().FirstOrDefault(h => string.Equals(h?["name"]?.ToString(), n, StringComparison.OrdinalIgnoreCase))?["value"]?.ToString() ?? "";
                return $"- id={id} | {H("Date")} | from {H("From")} | {H("Subject")} | {System.Net.WebUtility.HtmlDecode(m?["snippet"]?.ToString() ?? "")} | https://mail.google.com/mail/u/0/#all/{id}";
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { return $"- id={id} | (details unavailable)"; }
            finally { gate.Release(); }
        }));
        return string.Join("\n", lines);
    }

    private static async Task<string> GmailReadAsync(string token, string id, CancellationToken ct)
    {
        var m = await GetAsync($"https://gmail.googleapis.com/gmail/v1/users/me/messages/{Uri.EscapeDataString(id)}?format=full", token, ct);
        string H(string n) => m?["payload"]?["headers"]?.AsArray().FirstOrDefault(h => string.Equals(h?["name"]?.ToString(), n, StringComparison.OrdinalIgnoreCase))?["value"]?.ToString() ?? "";
        string? plain = null, html = null;
        void Walk(JsonNode? part)
        {
            if (part == null) return;
            var mime = part["mimeType"]?.ToString();
            var data = part["body"]?["data"]?.ToString();
            if (data != null)
            {
                var text = Encoding.UTF8.GetString(Convert.FromBase64String(data.Replace('-', '+').Replace('_', '/').PadRight(data.Length + (4 - data.Length % 4) % 4, '=')));
                if (mime == "text/plain") plain ??= text;
                else if (mime == "text/html") html ??= text;
            }
            foreach (var p in part["parts"]?.AsArray() ?? new JsonArray()) Walk(p);
        }
        Walk(m?["payload"]);
        return $"Subject: {H("Subject")}\nFrom: {H("From")}\nTo: {H("To")}\nDate: {H("Date")}\nLink: https://mail.google.com/mail/u/0/#all/{id}\n\n{Clip(plain ?? Plain(html), 8000)}";
    }

    // ---- Google Drive
    private static async Task<string> DriveSearchAsync(string token, string q, int max, CancellationToken ct, string? mime = null)
    {
        var esc = q.Replace("\\", "\\\\").Replace("'", "\\'");
        var query = $"(name contains '{esc}' or fullText contains '{esc}') and trashed = false" + (mime != null ? $" and mimeType = '{mime}'" : "");
        var r = await GetAsync($"https://www.googleapis.com/drive/v3/files?pageSize={max}&q={Uri.EscapeDataString(query)}&fields=files(id,name,mimeType,modifiedTime,webViewLink,owners(displayName))&orderBy=modifiedTime desc", token, ct);
        var files = r?["files"]?.AsArray() ?? new JsonArray();
        if (files.Count == 0) return "No files match.";
        return string.Join("\n", files.Select(f => $"- id={f?["id"]} | {f?["name"]} | {f?["mimeType"]} | owner {f?["owners"]?[0]?["displayName"]} | modified {f?["modifiedTime"]} | {f?["webViewLink"]}"));
    }

    private static async Task<string> DriveReadAsync(string token, string id, CancellationToken ct)
    {
        var meta = await GetAsync($"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(id)}?fields=id,name,mimeType,webViewLink", token, ct);
        var mime = meta?["mimeType"]?.ToString() ?? "";
        var exportAs = mime switch
        {
            "application/vnd.google-apps.document" => "text/plain",
            "application/vnd.google-apps.presentation" => "text/plain",
            "application/vnd.google-apps.spreadsheet" => "text/csv",
            _ => null,
        };
        string text;
        if (exportAs != null) text = await GetTextAsync($"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(id)}/export?mimeType={Uri.EscapeDataString(exportAs)}", token, ct);
        else if (mime.StartsWith("text/") || mime is "application/json" or "text/csv") text = await GetTextAsync($"https://www.googleapis.com/drive/v3/files/{Uri.EscapeDataString(id)}?alt=media", token, ct);
        else return $"{meta?["name"]} ({mime}) can't be read as text here. Link: {meta?["webViewLink"]}";
        return $"File: {meta?["name"]}\nLink: {meta?["webViewLink"]}\n\n{Clip(text, 12000)}";
    }

    // ---- Microsoft Teams and Outlook drafts (Microsoft Graph)

    /// <summary>a Teams message as one line: time, sender, text (HTML stripped), link</summary>
    private static string TeamsLine(JsonNode? m)
    {
        var body = m?["body"]?["contentType"]?.ToString() == "html" ? Plain(m?["body"]?["content"]?.ToString()) : m?["body"]?["content"]?.ToString();
        var who = m?["from"]?["user"]?["displayName"]?.ToString() ?? m?["from"]?["application"]?["displayName"]?.ToString() ?? "system";
        return $"- {m?["createdDateTime"]} | from {who} | {Clip(body?.Trim(), 400)}{(m?["webUrl"] != null ? $" | {m?["webUrl"]}" : "")}";
    }

    /// <summary>
    /// The person's chats, most recently active first, each with its newest message. (The chat list's own message
    /// preview needs Chat.Read; reading each chat's newest message only needs ChatMessage.Read.)
    /// </summary>
    private static async Task<string> TeamsChatsAsync(string token, int max, CancellationToken ct)
    {
        var r = await GetAsync($"{Graph}/me/chats?$top=50&$expand=members", token, ct);
        var chats = (r?["value"]?.AsArray() ?? new JsonArray())
            .OrderByDescending(c => DateTime.TryParse(c?["lastUpdatedDateTime"]?.ToString(), out var t) ? t : DateTime.MinValue)
            .Take(Math.Clamp(max, 1, 25)).ToList();
        if (chats.Count == 0) return "No Teams chats.";
        var lines = await Task.WhenAll(chats.Select(async c =>
        {
            var names = string.Join(", ", (c?["members"]?.AsArray() ?? new JsonArray()).Select(x => x?["displayName"]?.ToString()).Where(x => !string.IsNullOrEmpty(x)).Take(6));
            JsonNode? last = null;
            try
            {
                last = ((await GetAsync($"{Graph}/chats/{Uri.EscapeDataString(c?["id"]?.ToString() ?? "")}/messages?$top=5", token, ct))?["value"]?.AsArray() ?? new JsonArray())
                    .FirstOrDefault(m => m?["messageType"]?.ToString() is null or "message");
            }
            catch (HttpRequestException) { /* the chat's still listed */ }
            var preview = last?["body"]?["contentType"]?.ToString() == "html" ? Plain(last?["body"]?["content"]?.ToString()) : last?["body"]?["content"]?.ToString();
            var who = string.IsNullOrEmpty(c?["topic"]?.ToString()) ? names : $"{c?["topic"]} ({names})";
            return $"- chat_id={c?["id"]} | {c?["chatType"]} | {who} | last {last?["createdDateTime"] ?? c?["lastUpdatedDateTime"]} from {last?["from"]?["user"]?["displayName"] ?? "?"}: {Clip(preview?.Trim(), 160)} | {c?["webUrl"]}";
        }));
        return string.Join("\n", lines);
    }

    private static async Task<string> TeamsMessagesAsync(string token, string path, int max, CancellationToken ct)
    {
        var r = await GetAsync($"{Graph}{path}?$top={Math.Clamp(max, 1, 50)}", token, ct);
        var msgs = (r?["value"]?.AsArray() ?? new JsonArray()).Where(m => m?["messageType"]?.ToString() is null or "message").ToList();
        return msgs.Count == 0 ? "No messages." : string.Join("\n", msgs.Select(TeamsLine));
    }

    private static async Task<string> TeamsTeamsAsync(string token, CancellationToken ct)
    {
        var teams = (await GetAsync($"{Graph}/me/joinedTeams?$select=id,displayName", token, ct))?["value"]?.AsArray() ?? new JsonArray();
        if (teams.Count == 0) return "The person isn't a member of any team.";
        var sb = new StringBuilder();
        foreach (var t in teams.Take(20))
        {
            sb.AppendLine($"- team_id={t?["id"]} | {t?["displayName"]}");
            try
            {
                var chans = (await GetAsync($"{Graph}/teams/{t?["id"]}/channels?$select=id,displayName", token, ct))?["value"]?.AsArray() ?? new JsonArray();
                foreach (var c in chans) sb.AppendLine($"    - channel_id={c?["id"]} | #{c?["displayName"]}");
            }
            catch (HttpRequestException) { sb.AppendLine("    (channels couldn't be listed)"); }
        }
        return sb.ToString().TrimEnd();
    }

    private static async Task<string> TeamsSendAsync(string token, string path, string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return "TOOL ERROR: no message text.";
        var r = await SendJsonAsync(HttpMethod.Post, $"{Graph}{path}", token, new JsonObject { ["body"] = new JsonObject { ["contentType"] = "text", ["content"] = text } }, ct);
        return $"Posted the message in Teams. Link: {r?["webUrl"]}";
    }

    private static async Task<string> OutlookUnreadAsync(string token, int days, int max, CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddDays(-Math.Clamp(days, 1, 30)).ToString("yyyy-MM-ddTHH:mm:ssZ");
        var r = await GetAsync($"{Graph}/me/mailFolders/inbox/messages?$filter={Uri.EscapeDataString($"isRead eq false and receivedDateTime ge {since}")}&$orderby=receivedDateTime desc&$top={Math.Clamp(max, 1, 50)}&$select=id,subject,from,receivedDateTime,bodyPreview,webLink", token, ct);
        var items = r?["value"]?.AsArray() ?? new JsonArray();
        if (items.Count == 0) return "No emails match.";
        return string.Join("\n", items.Select(m => $"- id={m?["id"]} | {m?["receivedDateTime"]} | from {m?["from"]?["emailAddress"]?["name"]} <{m?["from"]?["emailAddress"]?["address"]}> | {m?["subject"]} | {Clip(m?["bodyPreview"]?.ToString(), 200)} | {m?["webLink"]}"));
    }

    private static async Task<string> OutlookDraftAsync(string token, string id, string text, bool all, CancellationToken ct)
    {
        var draft = await SendJsonAsync(HttpMethod.Post, $"{Graph}/me/messages/{Uri.EscapeDataString(id)}/{(all ? "createReplyAll" : "createReply")}", token,
            new JsonObject { ["comment"] = text }, ct);
        return $"Saved a reply in your Outlook Drafts (not sent): \"{draft?["subject"]}\". Open it to review and send: {draft?["webLink"]}";
    }

    // ---- writing to OneDrive and SharePoint (Microsoft Graph)

    public sealed record MsSite(string Id, string Name, string Url);

    /// <summary>SharePoint sites the person can open: the ones they follow first, then a search</summary>
    public static async Task<List<MsSite>> SitesAsync(string token, string? query, CancellationToken ct)
    {
        var sites = new List<MsSite>();
        void Add(JsonNode? list)
        {
            foreach (var s in list?["value"]?.AsArray() ?? new JsonArray())
            {
                var id = s?["id"]?.ToString();
                if (string.IsNullOrEmpty(id) || sites.Any(x => x.Id == id)) continue;
                sites.Add(new MsSite(id, s?["displayName"]?.ToString() ?? s?["name"]?.ToString() ?? "Site", s?["webUrl"]?.ToString() ?? ""));
            }
        }
        HttpRequestException? failed = null;
        async Task Try(Func<Task> step)
        {
            try { await step(); }
            catch (HttpRequestException ex) { failed ??= ex; }
        }
        if (string.IsNullOrWhiteSpace(query))
        {
            // the organisation's main site always exists, even before search has indexed anything
            await Try(async () =>
            {
                var root = await GetAsync($"{Graph}/sites/root?$select=id,displayName,name,webUrl", token, ct);
                if (root != null) Add(new JsonObject { ["value"] = new JsonArray(root.DeepClone()) });
            });
            await Try(async () => Add(await GetAsync($"{Graph}/me/followedSites?$select=id,displayName,name,webUrl", token, ct)));
        }
        await Try(async () => Add(await GetAsync($"{Graph}/sites?search={Uri.EscapeDataString(string.IsNullOrWhiteSpace(query) ? "*" : query)}&$select=id,displayName,name,webUrl&$top=25", token, ct)));
        // nothing worked: say why (SharePoint not ready, no permission …)
        if (sites.Count == 0 && failed != null) throw failed;
        return sites.Take(30).ToList();
    }

    private static async Task<string> SitesTextAsync(string token, string query, CancellationToken ct)
    {
        var sites = await SitesAsync(token, query, ct);
        return sites.Count == 0 ? "No SharePoint sites found." : string.Join("\n", sites.Select(s => $"- {s.Name} | id={s.Id} | {s.Url}"));
    }

    /// <summary>"me" or empty: the person's OneDrive; a site id ("host,guid,guid"); otherwise the best match by name</summary>
    private static async Task<(string Drive, string Where)> DriveOfAsync(string token, string? site, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(site) || site is "me" or "onedrive" or "OneDrive") return ("/me/drive", "your OneDrive");
        if (site.Count(c => c == ',') == 2) return ($"/sites/{site}/drive", "SharePoint");
        var match = (await SitesAsync(token, site, ct)).FirstOrDefault()
            ?? throw new HttpRequestException($"No SharePoint site matches \"{site}\".");
        return ($"/sites/{match.Id}/drive", match.Name);
    }

    /// <summary>
    /// A file into OneDrive or a SharePoint library (folder created as needed, a name clash gets a new name). Small files
    /// go up in one request; larger ones in 5 MB pieces through an upload session. Returns id, name and its web link.
    /// </summary>
    public static async Task<(string Id, string Name, string Link, string Where)> UploadToMicrosoftAsync(string token, string? site, string folder, string name,
        byte[] bytes, string contentType, CancellationToken ct)
    {
        var (drive, where) = await DriveOfAsync(token, site, ct);
        var path = string.Join('/', (string.IsNullOrWhiteSpace(folder) ? "PulseIQ" : folder.Trim('/')).Split('/').Append(name).Select(Uri.EscapeDataString));
        JsonNode? item;
        if (bytes.Length <= 4 * 1024 * 1024)
        {
            using var req = new HttpRequestMessage(HttpMethod.Put, $"{Graph}{drive}/root:/{path}:/content?@microsoft.graph.conflictBehavior=rename") { Content = new ByteArrayContent(bytes) };
            req.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var res = await Http.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{(int)res.StatusCode}: {Clip(text, 300)}");
            item = JsonNode.Parse(text);
        }
        else
        {
            var session = await SendJsonAsync(HttpMethod.Post, $"{Graph}{drive}/root:/{path}:/createUploadSession", token,
                new JsonObject { ["item"] = new JsonObject { ["@microsoft.graph.conflictBehavior"] = "rename" } }, ct);
            var url = session?["uploadUrl"]?.ToString() ?? throw new HttpRequestException("OneDrive didn't start the upload.");
            item = null;
            const int piece = 5 * 1024 * 1024 + 2 * 320 * 1024; // a multiple of 320 KiB
            for (var at = 0; at < bytes.Length; at += piece)
            {
                var len = Math.Min(piece, bytes.Length - at);
                using var req = new HttpRequestMessage(HttpMethod.Put, url) { Content = new ByteArrayContent(bytes, at, len) };
                req.Content.Headers.ContentRange = new ContentRangeHeaderValue(at, at + len - 1, bytes.Length);
                using var res = await Http.SendAsync(req, ct); // the upload URL carries its own authorization
                var text = await res.Content.ReadAsStringAsync(ct);
                if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{(int)res.StatusCode}: {Clip(text, 300)}");
                if (at + len >= bytes.Length) item = JsonNode.Parse(text);
            }
        }
        return (item?["id"]?.ToString() ?? "", item?["name"]?.ToString() ?? name, item?["webUrl"]?.ToString() ?? "", where);
    }

    private static async Task<string> MsDocCreateAsync(string token, string title, string markdown, string site, string folder, CancellationToken ct)
    {
        var doc = new ValuePulse.Backend.API.Service.WorkDoc
        {
            Kind = "document", Format = "docx", Title = title, Date = DateTime.Now.ToString("MMMM d, yyyy"),
            Sections = new() { new ValuePulse.Backend.API.Service.WorkSection { Heading = "", Markdown = markdown } },
        };
        var bytes = ValuePulse.Backend.API.Service.WorkFiles.Docx(doc, plain: true);
        var safe = Regex.Replace(title, @"[\\/:*?""<>|#%]+", " ").Trim();
        var (id, name, link, where) = await UploadToMicrosoftAsync(token, site, folder, (safe.Length > 0 ? safe : "Untitled") + ".docx", bytes,
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document", ct);
        return $"Created the Word document \"{name}\" in {where} (id={id}). Link: {link}";
    }

    // ---- writing to Google (Docs, Sheets, files saved from PulseIQ)

    private static async Task<JsonNode?> SendJsonAsync(HttpMethod method, string url, string token, JsonNode body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await Http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{(int)res.StatusCode}: {Clip(text, 300)}");
        return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
    }

    /// <summary>
    /// A file into the person's Google Drive (drive.file: only files PulseIQ creates). With convertTo, Google turns it
    /// into its own format: .pptx into Slides, .docx into Docs, .xlsx into Sheets, editable there. Returns id, name, link.
    /// </summary>
    public static async Task<(string Id, string Name, string Link)> UploadToDriveAsync(string token, string name, byte[] bytes, string contentType, string? convertTo, CancellationToken ct)
    {
        var meta = new JsonObject { ["name"] = convertTo != null ? Path.GetFileNameWithoutExtension(name) : name };
        if (convertTo != null) meta["mimeType"] = convertTo;
        var boundary = "pulseiq" + Guid.NewGuid().ToString("N");
        using var content = new MultipartContent("related", boundary);
        content.Add(new StringContent(meta.ToJsonString(), Encoding.UTF8, "application/json"));
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(file);
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart&fields=id,name,webViewLink") { Content = content };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var res = await Http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"{(int)res.StatusCode}: {Clip(text, 300)}");
        var r = JsonNode.Parse(text);
        return (r?["id"]?.ToString() ?? "", r?["name"]?.ToString() ?? name, r?["webViewLink"]?.ToString() ?? "");
    }

    private static async Task<string> DocCreateAsync(string token, string title, string markdown, CancellationToken ct)
    {
        // the report builder makes a styled .docx (headings, lists, tables); Google converts it into a native Doc
        var doc = new ValuePulse.Backend.API.Service.WorkDoc
        {
            Kind = "document", Format = "docx", Title = title, Date = DateTime.Now.ToString("MMMM d, yyyy"),
            Sections = new() { new ValuePulse.Backend.API.Service.WorkSection { Heading = "", Markdown = markdown } },
        };
        var bytes = ValuePulse.Backend.API.Service.WorkFiles.Docx(doc, plain: true);
        var (id, name, link) = await UploadToDriveAsync(token, title + ".docx", bytes, "application/vnd.openxmlformats-officedocument.wordprocessingml.document", "application/vnd.google-apps.document", ct);
        return $"Created the Google Doc \"{name}\" (id={id}). Link: {link}";
    }

    private static async Task<string> DocAppendAsync(string token, string id, string text, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["requests"] = new JsonArray(new JsonObject { ["insertText"] = new JsonObject { ["endOfSegmentLocation"] = new JsonObject(), ["text"] = "\n" + text } }),
        };
        await SendJsonAsync(HttpMethod.Post, $"https://docs.googleapis.com/v1/documents/{Uri.EscapeDataString(id)}:batchUpdate", token, body, ct);
        return $"Added {text.Length} characters to the end of the document. Link: https://docs.google.com/document/d/{id}/edit";
    }

    private static async Task<string> FirstSheetAsync(string token, string id, CancellationToken ct)
    {
        var meta = await GetAsync($"https://sheets.googleapis.com/v4/spreadsheets/{Uri.EscapeDataString(id)}?fields=sheets.properties.title", token, ct);
        return meta?["sheets"]?[0]?["properties"]?["title"]?.ToString() ?? "Sheet1";
    }

    private static async Task<string> SheetReadAsync(string token, string id, string range, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(range)) range = $"'{(await FirstSheetAsync(token, id, ct)).Replace("'", "''")}'";
        var r = await GetAsync($"https://sheets.googleapis.com/v4/spreadsheets/{Uri.EscapeDataString(id)}/values/{Uri.EscapeDataString(range)}", token, ct);
        var rows = r?["values"]?.AsArray() ?? new JsonArray();
        if (rows.Count == 0) return "The range is empty.";
        var lines = rows.Take(200).Select(row => string.Join(" | ", (row?.AsArray() ?? new JsonArray()).Select(c => c?.ToString() ?? "")));
        return $"Range {r?["range"]} ({rows.Count} rows{(rows.Count > 200 ? ", first 200 shown" : "")}). Link: https://docs.google.com/spreadsheets/d/{id}/edit\n" + string.Join("\n", lines);
    }

    private static JsonArray Rows(JsonArray? rows) =>
        new((rows ?? new JsonArray()).Take(5000).Select(r => (JsonNode)new JsonArray((r as JsonArray ?? new JsonArray { r?.DeepClone() }).Select(c => (JsonNode?)c?.DeepClone()).ToArray())).ToArray());

    private static async Task<string> SheetCreateAsync(string token, string title, JsonArray? rows, CancellationToken ct)
    {
        var created = await SendJsonAsync(HttpMethod.Post, "https://sheets.googleapis.com/v4/spreadsheets", token, new JsonObject { ["properties"] = new JsonObject { ["title"] = title } }, ct);
        var id = created?["spreadsheetId"]?.ToString() ?? throw new HttpRequestException("Google didn't return the new spreadsheet.");
        var values = Rows(rows);
        if (values.Count > 0)
        {
            var sheet = created?["sheets"]?[0]?["properties"]?["title"]?.ToString() ?? "Sheet1";
            await SendJsonAsync(HttpMethod.Put, $"https://sheets.googleapis.com/v4/spreadsheets/{id}/values/{Uri.EscapeDataString($"'{sheet}'!A1")}?valueInputOption=USER_ENTERED", token, new JsonObject { ["values"] = values }, ct);
        }
        return $"Created the Google Sheet \"{title}\" with {values.Count} rows (id={id}). Link: {created?["spreadsheetUrl"]}";
    }

    private static async Task<string> SheetAppendAsync(string token, string id, JsonArray? rows, string sheet, CancellationToken ct)
    {
        var values = Rows(rows);
        if (values.Count == 0) return "TOOL ERROR: no rows to add.";
        if (string.IsNullOrWhiteSpace(sheet)) sheet = await FirstSheetAsync(token, id, ct);
        var r = await SendJsonAsync(HttpMethod.Post, $"https://sheets.googleapis.com/v4/spreadsheets/{Uri.EscapeDataString(id)}/values/{Uri.EscapeDataString($"'{sheet.Replace("'", "''")}'")}:append?valueInputOption=USER_ENTERED&insertDataOption=INSERT_ROWS", token, new JsonObject { ["values"] = values }, ct);
        return $"Added {values.Count} rows to {sheet} ({r?["updates"]?["updatedRange"]}). Link: https://docs.google.com/spreadsheets/d/{id}/edit";
    }

    // ---- Google Calendar
    private static async Task<string> GoogleEventsAsync(string token, string min, string max, string q, CancellationToken ct)
    {
        var from = Range(min, max, out var to);
        var url = $"https://www.googleapis.com/calendar/v3/calendars/primary/events?singleEvents=true&orderBy=startTime&maxResults=25&timeMin={Uri.EscapeDataString(from)}&timeMax={Uri.EscapeDataString(to)}" + (q != "" ? $"&q={Uri.EscapeDataString(q)}" : "");
        var r = await GetAsync(url, token, ct);
        var items = r?["items"]?.AsArray() ?? new JsonArray();
        if (items.Count == 0) return "No events in that period.";
        return string.Join("\n", items.Select(e => $"- {e?["start"]?["dateTime"] ?? e?["start"]?["date"]} → {e?["end"]?["dateTime"] ?? e?["end"]?["date"]} | {e?["summary"]} | {e?["location"]} | organizer {e?["organizer"]?["email"]} | {e?["attendees"]?.AsArray().Count ?? 0} attendees | {e?["htmlLink"]}"));
    }

    // ---- Microsoft Graph
    private const string Graph = "https://graph.microsoft.com/v1.0";

    private static async Task<string> GraphMailSearchAsync(string token, string q, int max, CancellationToken ct)
    {
        var r = await GetAsync($"{Graph}/me/messages?$top={max}&$search={Uri.EscapeDataString($"\"{q.Replace("\"", "")}\"")}&$select=id,subject,from,receivedDateTime,bodyPreview,webLink", token, ct);
        var items = r?["value"]?.AsArray() ?? new JsonArray();
        if (items.Count == 0) return "No emails match.";
        return string.Join("\n", items.Select(m => $"- id={m?["id"]} | {m?["receivedDateTime"]} | from {m?["from"]?["emailAddress"]?["address"]} | {m?["subject"]} | {Clip(m?["bodyPreview"]?.ToString(), 200)} | {m?["webLink"]}"));
    }

    private static async Task<string> GraphMailReadAsync(string token, string id, CancellationToken ct)
    {
        var m = await GetAsync($"{Graph}/me/messages/{Uri.EscapeDataString(id)}?$select=subject,from,toRecipients,receivedDateTime,body,webLink", token, ct);
        var body = m?["body"]?["contentType"]?.ToString() == "html" ? Plain(m?["body"]?["content"]?.ToString()) : m?["body"]?["content"]?.ToString();
        return $"Subject: {m?["subject"]}\nFrom: {m?["from"]?["emailAddress"]?["address"]}\nDate: {m?["receivedDateTime"]}\nLink: {m?["webLink"]}\n\n{Clip(body, 8000)}";
    }

    private static async Task<string> GraphFilesAsync(string token, string q, CancellationToken ct)
    {
        var r = await GetAsync($"{Graph}/me/drive/root/search(q='{Uri.EscapeDataString(q.Replace("'", "''"))}')?$top=15&$select=id,name,webUrl,lastModifiedDateTime,file,size", token, ct);
        var items = r?["value"]?.AsArray() ?? new JsonArray();
        if (items.Count == 0) return "No files match.";
        return string.Join("\n", items.Select(f => $"- id={f?["id"]} | {f?["name"]} | {f?["file"]?["mimeType"]} | modified {f?["lastModifiedDateTime"]} | {f?["webUrl"]}"));
    }

    private static async Task<string> GraphFileReadAsync(string token, string id, CancellationToken ct)
    {
        var meta = await GetAsync($"{Graph}/me/drive/items/{Uri.EscapeDataString(id)}?$select=name,webUrl,file", token, ct);
        var name = meta?["name"]?.ToString() ?? "";
        if (!Regex.IsMatch(name, @"\.(txt|csv|md|json|log|xml|html?)$", RegexOptions.IgnoreCase))
            return $"{name} can't be read as text here. Link: {meta?["webUrl"]}";
        var text = await GetTextAsync($"{Graph}/me/drive/items/{Uri.EscapeDataString(id)}/content", token, ct);
        return $"File: {name}\nLink: {meta?["webUrl"]}\n\n{Clip(text, 12000)}";
    }

    private static async Task<string> GraphEventsAsync(string token, string min, string max, CancellationToken ct)
    {
        var from = Range(min, max, out var to);
        var r = await GetAsync($"{Graph}/me/calendarView?startDateTime={Uri.EscapeDataString(from)}&endDateTime={Uri.EscapeDataString(to)}&$top=25&$orderby=start/dateTime&$select=subject,start,end,location,organizer,attendees,webLink", token, ct);
        var items = r?["value"]?.AsArray() ?? new JsonArray();
        if (items.Count == 0) return "No events in that period.";
        return string.Join("\n", items.Select(e => $"- {e?["start"]?["dateTime"]} → {e?["end"]?["dateTime"]} (UTC) | {e?["subject"]} | {e?["location"]?["displayName"]} | organizer {e?["organizer"]?["emailAddress"]?["address"]} | {e?["attendees"]?.AsArray().Count ?? 0} attendees | {e?["webLink"]}"));
    }

    /// <summary>The signed-in account, shown on the connector card.</summary>
    public static async Task<string?> AccountAsync(string provider, string token, CancellationToken ct)
    {
        try
        {
            if (provider is "gmail" or "google-drive" or "google-calendar")
                return (await GetAsync("https://openidconnect.googleapis.com/v1/userinfo", token, ct))?["email"]?.ToString();
            if (provider is "google-docs" or "google-sheets")
                return (await GetAsync("https://openidconnect.googleapis.com/v1/userinfo", token, ct))?["email"]?.ToString();
            if (provider is "microsoft-365" or "sharepoint" or "teams")
            {
                var me = await GetAsync($"{Graph}/me?$select=mail,userPrincipalName", token, ct);
                return me?["mail"]?.ToString() ?? me?["userPrincipalName"]?.ToString();
            }
        }
        catch { /* the account name is a nicety */ }
        return null;
    }
}
