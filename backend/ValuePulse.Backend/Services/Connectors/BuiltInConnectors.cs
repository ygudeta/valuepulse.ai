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
        "google-calendar" => new()
        {
            new() { Name = "list_events", Description = "List events in the person's primary Google Calendar between two times (ISO 8601), optionally matching words.", InputSchema = Schema(("time_min", "string", "start, ISO 8601 (default now)", false), ("time_max", "string", "end, ISO 8601 (default 14 days later)", false), ("query", "string", "words to match", false)) },
        },
        "microsoft-365" => new()
        {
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
            ("google-calendar", "list_events") => await GoogleEventsAsync(token, S("time_min"), S("time_max"), S("query"), ct),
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
    private static async Task<string> DriveSearchAsync(string token, string q, int max, CancellationToken ct)
    {
        var esc = q.Replace("\\", "\\\\").Replace("'", "\\'");
        var query = $"(name contains '{esc}' or fullText contains '{esc}') and trashed = false";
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
            if (provider == "microsoft-365")
            {
                var me = await GetAsync($"{Graph}/me?$select=mail,userPrincipalName", token, ct);
                return me?["mail"]?.ToString() ?? me?["userPrincipalName"]?.ToString();
            }
        }
        catch { /* the account name is a nicety */ }
        return null;
    }
}
