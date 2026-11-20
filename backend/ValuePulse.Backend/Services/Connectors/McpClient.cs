using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ValuePulse.Backend.API.Services.Connectors;

/// <summary>An MCP tool as the agent sees it (remote MCP servers and the built-in adapters alike).</summary>
public sealed class ConnectorTool
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public JsonNode? InputSchema { get; set; }
}

public sealed class McpAuthRequiredException : Exception
{
    public string? ResourceMetadataUrl { get; }
    public McpAuthRequiredException(string? resourceMetadata, string? reason = null)
        : base("The MCP server needs you to sign in." + (string.IsNullOrWhiteSpace(reason) ? "" : $" ({reason})")) => ResourceMetadataUrl = resourceMetadata;
}

/// <summary>
/// A minimal MCP client over Streamable HTTP (protocol 2025-06-18): initialize, tools/list, tools/call. Responses may
/// come back as JSON or as a server-sent event stream; both are read. A 401 surfaces the server's protected-resource
/// metadata so the OAuth flow can start.
/// </summary>
public sealed class McpClient
{
    public const string ProtocolVersion = "2025-06-18";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly string _url;
    private readonly string? _token;
    private string? _session;
    private string _protocol = ProtocolVersion;
    private int _id;

    public McpClient(string url, string? bearerToken)
    {
        _url = url;
        _token = bearerToken;
    }

    public async Task InitializeAsync(CancellationToken ct)
    {
        var result = await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = ProtocolVersion,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "ValuePulse PulseIQ", ["version"] = "1.0" },
        }, ct);
        _protocol = result?["protocolVersion"]?.GetValue<string>() ?? ProtocolVersion;
        await NotifyAsync("notifications/initialized", ct);
    }

    public async Task<List<ConnectorTool>> ListToolsAsync(CancellationToken ct)
    {
        var tools = new List<ConnectorTool>();
        string? cursor = null;
        for (var page = 0; page < 10; page++)
        {
            var p = new JsonObject();
            if (cursor != null) p["cursor"] = cursor;
            var r = await RequestAsync("tools/list", p, ct);
            foreach (var t in r?["tools"]?.AsArray() ?? new JsonArray())
                tools.Add(new ConnectorTool
                {
                    Name = t?["name"]?.GetValue<string>() ?? "",
                    Description = t?["description"]?.GetValue<string>(),
                    InputSchema = t?["inputSchema"]?.DeepClone(),
                });
            cursor = r?["nextCursor"]?.GetValue<string>();
            if (string.IsNullOrEmpty(cursor)) break;
        }
        return tools.Where(t => t.Name != "").ToList();
    }

    /// <summary>The tool's text content (and resource links) as one string; tool errors come back as text too.</summary>
    public async Task<string> CallToolAsync(string name, JsonObject arguments, CancellationToken ct)
    {
        var r = await RequestAsync("tools/call", new JsonObject { ["name"] = name, ["arguments"] = arguments }, ct);
        var sb = new StringBuilder();
        if (r?["isError"]?.GetValue<bool>() == true) sb.Append("TOOL ERROR: ");
        foreach (var c in r?["content"]?.AsArray() ?? new JsonArray())
        {
            var type = c?["type"]?.GetValue<string>();
            if (type == "text") sb.AppendLine(c?["text"]?.GetValue<string>());
            else if (type == "resource_link") sb.AppendLine($"[{c?["name"]}]({c?["uri"]})");
            else if (type == "resource") sb.AppendLine(c?["resource"]?["text"]?.GetValue<string>() ?? c?["resource"]?["uri"]?.GetValue<string>());
        }
        if (sb.Length == 0 && r?["structuredContent"] != null) sb.Append(r["structuredContent"]!.ToJsonString());
        return sb.ToString().Trim();
    }

    private async Task NotifyAsync(string method, CancellationToken ct)
    {
        using var req = Build(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method });
        using var res = await Http.SendAsync(req, ct);
    }

    private HttpRequestMessage Build(JsonObject body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, _url) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (!string.IsNullOrEmpty(_token)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        if (_session != null) req.Headers.TryAddWithoutValidation("Mcp-Session-Id", _session);
        req.Headers.TryAddWithoutValidation("MCP-Protocol-Version", _protocol);
        return req;
    }

    private async Task<JsonNode?> RequestAsync(string method, JsonObject @params, CancellationToken ct)
    {
        var id = ++_id;
        using var req = Build(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = @params });
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            string? meta = null, reason = null;
            foreach (var h in res.Headers.WwwAuthenticate)
            {
                var m = System.Text.RegularExpressions.Regex.Match(h.Parameter ?? "", "resource_metadata=\"([^\"]+)\"");
                if (m.Success) meta = m.Groups[1].Value;
                // the server's reason ("invalid_token: audience mismatch" …), so a failed sign-in can be fixed
                var e = System.Text.RegularExpressions.Regex.Match(h.Parameter ?? "", "error=\"([^\"]+)\"");
                var d = System.Text.RegularExpressions.Regex.Match(h.Parameter ?? "", "error_description=\"([^\"]+)\"");
                if (e.Success) reason = e.Groups[1].Value + (d.Success ? ": " + d.Groups[1].Value : "");
            }
            if (reason == null)
            {
                var body = await res.Content.ReadAsStringAsync(ct);
                if (!string.IsNullOrWhiteSpace(body)) reason = body.Length > 200 ? body[..200] : body;
            }
            throw new McpAuthRequiredException(meta, reason);
        }
        if (res.Headers.TryGetValues("Mcp-Session-Id", out var sid)) _session = sid.FirstOrDefault() ?? _session;
        if (!res.IsSuccessStatusCode)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"The MCP server answered {(int)res.StatusCode}: {Trim(text, 200)}");
        }

        JsonNode? message = null;
        var type = res.Content.Headers.ContentType?.MediaType ?? "";
        if (type.Contains("event-stream"))
        {
            // read events until the response with our id arrives
            using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream);
            var data = new StringBuilder();
            string? line;
            while ((line = await reader.ReadLineAsync(ct)) != null)
            {
                if (line.StartsWith("data:")) data.Append(line[5..].TrimStart());
                else if (line.Length == 0 && data.Length > 0)
                {
                    var node = JsonNode.Parse(data.ToString());
                    data.Clear();
                    if (node?["id"]?.ToString() == id.ToString()) { message = node; break; }
                }
            }
            if (message == null && data.Length > 0) message = JsonNode.Parse(data.ToString());
        }
        else
        {
            message = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct));
        }
        if (message?["error"] is JsonNode err)
            throw new InvalidOperationException($"MCP {method} failed: {err["message"]?.GetValue<string>() ?? err.ToJsonString()}");
        return message?["result"];
    }

    private static string Trim(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}
