using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Platform;

public sealed class PlatformService
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>what it is, e.g. "SMTP mail server", "Optimisation solver service"</summary>
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    /// <summary>the product behind it, e.g. Postfix, Jitsi Meet, HiGHS</summary>
    [JsonPropertyName("product")] public string? Product { get; set; }
    /// <summary>host:port or URL, never credentials</summary>
    [JsonPropertyName("endpoint")] public string? Endpoint { get; set; }
    /// <summary>running | unreachable | not_configured | configured (no live check)</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "not_configured";
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("detail")] public string? Detail { get; set; }
    [JsonPropertyName("ms")] public double? Ms { get; set; }
    /// <summary>where it runs: Local Docker, Remote server, Cloud service</summary>
    [JsonPropertyName("location")] public string? Location { get; set; }
    /// <summary>a ValuePulse page to manage it</summary>
    [JsonPropertyName("manage")] public string? Manage { get; set; }
}

public sealed class PlatformGroup
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("services")] public List<PlatformService> Services { get; set; } = new();
}

/// <summary>
/// The servers the platform itself runs on, grouped by the module that uses them (core, DecisionIQ, CollabIQ, WorkIQ,
/// PulseIQ / AI), each checked live: address, whether it answers, its version. Addresses only, never credentials.
/// </summary>
public sealed class PlatformServicesService
{
    private readonly IConfiguration _config;
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _user;
    private readonly IServiceProvider _sp;
    private readonly ILogger<PlatformServicesService> _log;

    public PlatformServicesService(IConfiguration config, AppDbContext db, ICurrentUserContext user, IServiceProvider sp, ILogger<PlatformServicesService> log)
    { _config = config; _db = db; _user = user; _sp = sp; _log = log; }

    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        // local Docker services use self-signed certificates; this only checks that they answer
        ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
    }) { Timeout = TimeSpan.FromSeconds(3) };

    private static string Where(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint)) return "";
        var host = Regex.Match(endpoint, @"^(?:\w+://)?(?:[^@/]+@)?([^:/?#]+)").Groups[1].Value.ToLowerInvariant();
        if (host is "localhost" or "127.0.0.1" or "host.docker.internal" || host.StartsWith("vp-")) return "Local (Docker)";
        if (Regex.IsMatch(host, @"^(10|172\.(1[6-9]|2\d|3[01])|192\.168)\.") || Regex.IsMatch(host, @"^\d+\.\d+\.\d+\.\d+$")) return "Remote server";
        return "Cloud service";
    }

    /// <summary>host:port/db of a connection string, without user or password</summary>
    private static string? DbEndpoint(string? cs)
    {
        if (string.IsNullOrWhiteSpace(cs)) return null;
        string? Get(string k) => Regex.Match(cs, $@"(?:^|;)\s*{k}\s*=\s*([^;]+)", RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value.Trim() : null;
        return $"{Get("Host") ?? Get("Server") ?? "?"}:{Get("Port") ?? "5432"}/{Get("Database") ?? ""}";
    }

    private async Task<PlatformService> HttpCheck(PlatformService s, string? url, Func<string, HttpResponseMessage, string?>? version = null,
        Action<HttpRequestMessage>? prepare = null, bool anyResponse = false)
    {
        if (string.IsNullOrWhiteSpace(url)) { s.Status = "not_configured"; return s; }
        s.Location ??= Where(url);
        var sw = Stopwatch.StartNew();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            prepare?.Invoke(req);
            using var resp = await Http.SendAsync(req);
            // read bytes: some servers send charsets .NET doesn't know ("utf8")
            var body = Encoding.UTF8.GetString(await resp.Content.ReadAsByteArrayAsync());
            s.Ms = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
            s.Status = resp.IsSuccessStatusCode || anyResponse || (int)resp.StatusCode is 401 or 403 ? "running" : "unreachable";
            if ((int)resp.StatusCode is 401 or 403 && !resp.IsSuccessStatusCode) s.Detail ??= "Answers (sign-in required)";
            if (!resp.IsSuccessStatusCode && s.Status != "running") s.Detail = $"HTTP {(int)resp.StatusCode}";
            try { s.Version ??= version?.Invoke(body, resp); } catch { }
            s.Version ??= resp.Headers.Server.ToString() is { Length: > 0 } srv ? srv : null;
        }
        catch (Exception ex)
        {
            s.Ms = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
            s.Status = "unreachable";
            s.Detail = ex is TaskCanceledException ? "No answer within 3 s" : Clip(ex.InnerException?.Message ?? ex.Message, 140);
        }
        return s;
    }

    /// <summary>TCP connect, reading the greeting banner (SMTP / IMAP say who they are).</summary>
    private static async Task<PlatformService> TcpCheck(PlatformService s, string? host, int port, bool banner = true)
    {
        if (string.IsNullOrWhiteSpace(host) || port <= 0) { s.Status = "not_configured"; return s; }
        s.Endpoint = $"{host}:{port}";
        s.Location ??= Where(host);
        var sw = Stopwatch.StartNew();
        try
        {
            using var tcp = new TcpClient();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await tcp.ConnectAsync(host, port, cts.Token);
            s.Ms = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
            s.Status = "running";
            if (banner)
            {
                var stream = tcp.GetStream();
                var buf = new byte[512];
                using var read = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try
                {
                    var n = await stream.ReadAsync(buf, read.Token);
                    var text = Encoding.ASCII.GetString(buf, 0, n).Split('\n')[0].Trim();
                    // "220 mail.local ESMTP Postfix" / "* OK [CAPABILITY …] Dovecot ready."
                    s.Version = Regex.Match(text, @"(Postfix|Exim|Sendmail|Dovecot|Cyrus|Courier|Exchange|Microsoft|haraka|Maddy|Stalwart|GreenMail|docker-mailserver)[^\r\n]{0,30}", RegexOptions.IgnoreCase) is { Success: true } m
                        ? m.Value.Trim() : Clip(Regex.Replace(text, @"\[[^\]]*\]", "").Trim(), 60);
                }
                catch (OperationCanceledException) { s.Detail = "Port open (TLS-only, no plain greeting)"; }
            }
        }
        catch (Exception ex)
        {
            s.Ms = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
            s.Status = "unreachable";
            s.Detail = ex is OperationCanceledException ? "No answer within 3 s" : Clip(ex.Message, 140);
        }
        return s;
    }

    private static string Clip(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    private static string? Json(string body, params string[] path)
    {
        try
        {
            var e = JsonDocument.Parse(body).RootElement;
            foreach (var p in path) e = e.GetProperty(p);
            return e.ValueKind == JsonValueKind.String ? e.GetString() : e.ToString();
        }
        catch { return null; }
    }

    private void Basic(HttpRequestMessage req, string userKey, string passKey)
    {
        var u = _config[userKey];
        if (!string.IsNullOrEmpty(u)) req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{u}:{_config[passKey]}")));
    }

    public async Task<List<PlatformGroup>> ListAsync(CancellationToken ct)
    {
        var tasks = new List<(string Group, Task<PlatformService> Task)>();
        void Add(string group, Task<PlatformService> t) => tasks.Add((group, t));

        // ---------------- core platform
        Add("core", Task.Run(async () =>
        {
            var s = new PlatformService { Id = "postgres", Name = "Application database", Role = "Users, products, jobs, audit", Product = "PostgreSQL",
                Endpoint = DbEndpoint(_config.GetConnectionString("DefaultConnection")) };
            s.Location = Where(s.Endpoint);
            var sw = Stopwatch.StartNew();
            try
            {
                using var scope = _sp.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var conn = db.Database.GetDbConnection();
                await conn.OpenAsync(ct);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SHOW server_version";
                s.Version = "PostgreSQL " + (await cmd.ExecuteScalarAsync(ct))?.ToString()?.Split(' ')[0];
                await conn.CloseAsync();
                s.Status = "running";
            }
            catch (Exception ex) { s.Status = "unreachable"; s.Detail = Clip(ex.Message, 140); }
            s.Ms = Math.Round(sw.Elapsed.TotalMilliseconds, 1);
            return s;
        }));
        Add("core", Task.FromResult(new PlatformService
        {
            Id = "hangfire", Name = "Background jobs", Role = "Metadata extraction, lineage, schedules", Product = "Hangfire on PostgreSQL",
            Endpoint = DbEndpoint(_config.GetConnectionString("HangFireConnection")), Status = "configured",
            Location = Where(DbEndpoint(_config.GetConnectionString("HangFireConnection"))), Manage = "/jobs",
        }));
        Add("core", HttpCheck(new PlatformService { Id = "arango", Name = "Knowledge graph", Role = "Catalog, lineage, ontologies, dashboards", Product = "ArangoDB",
                Endpoint = _config["Arango:serverUrl"] }, string.IsNullOrEmpty(_config["Arango:serverUrl"]) ? null : _config["Arango:serverUrl"]!.TrimEnd('/') + "/_api/version",
            (b, _) => Json(b, "server") is { } srv ? $"{srv} {Json(b, "version")}" : null, r => Basic(r, "Arango:username", "Arango:password")));
        var qdrant = string.IsNullOrEmpty(_config["Qdrant:Host"]) ? null
            : $"{(_config["Qdrant:Https"]?.ToLowerInvariant() == "true" ? "https" : "http")}://{_config["Qdrant:Host"]}:{_config["Qdrant:Port"] ?? "6333"}";
        Add("core", HttpCheck(new PlatformService { Id = "qdrant", Name = "Vector search", Role = "Semantic search over tables, columns and WorkIQ files", Product = "Qdrant",
                Endpoint = qdrant }, qdrant, (b, _) => Json(b, "version") is { } v ? $"Qdrant {v}" : null,
            r => { if (!string.IsNullOrEmpty(_config["Qdrant:ApiKey"])) r.Headers.Add("api-key", _config["Qdrant:ApiKey"]); }));
        Add("core", HttpCheck(new PlatformService { Id = "sqlglot", Name = "SQL translation", Role = "Dialect translation, lineage parsing, read-only checks", Product = "SQLGlot service",
            Endpoint = _config["SqlGlot:BaseUrl"] }, _config["SqlGlot:BaseUrl"], anyResponse: true));
        Add("core", HttpCheck(new PlatformService { Id = "airflow", Name = "Pipelines", Role = "Data workflows", Product = "Apache Airflow", Endpoint = _config["Airflow:BaseUrl"] },
            string.IsNullOrEmpty(_config["Airflow:BaseUrl"]) ? null : _config["Airflow:BaseUrl"]!.TrimEnd('/') + "/health",
            (b, _) => Json(b, "metadatabase", "status") is { } st ? $"metadatabase {st}" : null, r => Basic(r, "Airflow:Username", "Airflow:Password")));

        // ---------------- DecisionIQ
        var diq = _config["DecisionIq:BaseUrl"];
        Add("decisioniq", HttpCheck(new PlatformService { Id = "decisioniq", Name = "Optimisation solver service", Role = "Builds and solves LP/MIP models (container vp-decisioniq)",
                Product = "DecisionIQ (FastAPI · PuLP)", Endpoint = diq, Manage = "/decisioniq" }, string.IsNullOrEmpty(diq) ? null : diq.TrimEnd('/') + "/health",
            (b, _) => $"HiGHS {Json(b, "highs")} · PuLP {Json(b, "pulp")}"));
        Add("decisioniq", Task.Run(async () =>
        {
            var s = new PlatformService { Id = "solvers", Name = "Solvers", Role = "Solver engines the service can run", Status = "configured", Endpoint = diq, Location = Where(diq) };
            try
            {
                using var scope = _sp.CreateScope();
                var list = await scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.DecisionIq.DecisionIqSolvers>().CatalogAsync(ct);
                var ready = list.Where(x => x.Available && x.Id != "compare").Select(x => x.Label).ToList();
                var off = list.Where(x => !x.Available && x.Id != "compare").Select(x => x.Label).ToList();
                s.Status = ready.Count > 0 ? "running" : "unreachable";
                s.Version = $"{ready.Count} ready";
                s.Detail = string.Join(", ", ready) + (off.Count > 0 ? $" · not set up: {string.Join(", ", off)}" : "");
            }
            catch (Exception ex) { s.Status = "unreachable"; s.Detail = Clip(ex.Message, 140); }
            return s;
        }));
        try
        {
            using var scope = _sp.CreateScope();
            var engines = await scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.Engines.ComposableEngineService>().ListAsync(ct);
            foreach (var e in engines)
            {
                var url = e.Type == "trino" ? e.Endpoint.TrimEnd('/') + "/v1/info" : null;
                var svc = new PlatformService
                {
                    Id = "engine:" + e.Key, Name = e.Name, Role = $"Composable engine · reads Iceberg via {string.Join(", ", e.Catalogs.Select(c => c.Name))}",
                    Product = e.Type switch { "trino" => "Trino", "spark" => "Apache Spark (Connect)", _ => "DuckDB (in the solver service)" },
                    Endpoint = e.Endpoint, Location = Where(e.Endpoint), Manage = "/connections",
                };
                if (url != null)
                    Add("decisioniq", HttpCheck(svc, url, (b, _) => Json(b, "nodeVersion", "version") is { } v ? $"Trino {v}" : null));
                else
                {
                    svc.Status = e.LastTest == null ? "configured" : e.LastTest.Ok ? "running" : "unreachable";
                    svc.Detail = e.LastTest == null ? "Not tested yet" : $"Last test {e.LastTest.At:MMM d HH:mm} · {(e.LastTest.Ok ? "read data" : "failed")}";
                    svc.Version = e.LastTest?.Engine;
                    Add("decisioniq", Task.FromResult(svc));
                }
            }
        }
        catch (Exception ex) { _log.LogWarning(ex, "Engines not listed"); }

        // ---------------- CollabIQ
        int Port(string k, int d) => int.TryParse(_config[k], out var p) ? p : d;
        Add("collabiq", TcpCheck(new PlatformService { Id = "smtp", Name = "Outgoing mail", Role = "Sends CollabIQ mail and invitations", Product = "SMTP" },
            _config["Collab:SmtpHost"], Port("Collab:SmtpPort", 587)));
        Add("collabiq", TcpCheck(new PlatformService { Id = "imap", Name = "Mailboxes", Role = "Reads CollabIQ mail", Product = "IMAP" },
            _config["Collab:ImapHost"], Port("Collab:ImapPort", 993)));
        Add("collabiq", HttpCheck(new PlatformService { Id = "caldav", Name = "Calendars", Role = "CollabIQ calendars and meeting invites", Product = "CalDAV",
            Endpoint = _config["Collab:CalDavUrl"] }, _config["Collab:CalDavUrl"], anyResponse: true));
        Add("collabiq", HttpCheck(new PlatformService { Id = "meet", Name = "Video meetings", Role = "CollabIQ meetings and recordings", Product = "Jitsi Meet",
            Endpoint = _config["Collab:MeetUrl"], Manage = "/collab" }, _config["Collab:MeetUrl"], anyResponse: true));
        Add("collabiq", HttpCheck(new PlatformService { Id = "webmail", Name = "Webmail", Role = "Browser mail client", Endpoint = _config["Collab:WebmailUrl"] },
            _config["Collab:WebmailUrl"], anyResponse: true));
        if (!string.IsNullOrEmpty(_config["Collab:MailDomain"]))
            Add("collabiq", Task.FromResult(new PlatformService { Id = "maildomain", Name = "Mail domain", Role = "Addresses people get in CollabIQ", Endpoint = "@" + _config["Collab:MailDomain"], Status = "configured" }));

        // ---------------- WorkIQ
        Add("workiq", Task.Run(async () =>
        {
            var s = new PlatformService { Id = "workiq-storage", Name = "File storage", Role = "WorkIQ documents, sheets, slides, PDFs", Manage = "/workiq" };
            try
            {
                using var scope = _sp.CreateScope();
                var settings = await scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Services.WorkIq.WorkIqService>().GetSettingsAsync(_user.CompanyId, ct);
                var conn = settings.ConnectionId is long cid ? await _db.Connections.Where(c => c.Id == cid).Select(c => new { c.Name, c.PlatformName }).FirstOrDefaultAsync(ct) : null;
                static string? Store(string? p) => p?.ToLowerInvariant() switch
                {
                    "s3" or "amazon_s3" => "Amazon S3", "azure" or "adls" or "azure_storage" => "Azure Blob / ADLS",
                    "gcs" or "google_cloud_storage" => "Google Cloud Storage", "local" => "Local disk", _ => null,
                };
                s.Product = Store(settings.Provider) ?? Store(conn?.PlatformName) ?? conn?.PlatformName ?? settings.Provider;
                s.Endpoint = conn != null ? $"{conn.Name} ({conn.PlatformName})" : settings.Provider == "local" ? (_config["WorkIq:LocalRoot"] ?? "server disk") : null;
                s.Location = settings.Provider == "local" ? "Local (server disk)" : "Cloud service";
                s.Status = settings.Status is "error" ? "unreachable" : "running";
                s.Detail = settings.LastError ?? (settings.LastSyncAt is { } at ? $"Last sync {at:MMM d HH:mm}{(settings.PendingSync > 0 ? $" · {settings.PendingSync} waiting" : "")}" : null);
            }
            catch (Exception ex) { s.Status = "unreachable"; s.Detail = Clip(ex.Message, 140); }
            return s;
        }));
        Add("workiq", Task.FromResult(new PlatformService { Id = "workiq-index", Name = "Document index", Role = "Semantic search over WorkIQ files", Product = "Qdrant",
            Endpoint = qdrant, Status = "configured", Location = Where(qdrant), Detail = "Same vector service as the catalog" }));

        // ---------------- PulseIQ / AI
        Add("ai", HttpCheck(new PlatformService { Id = "ai-orchestrator", Name = "AI model gateway", Role = "PulseIQ, agents, descriptions (Azure AI Foundry)",
            Product = "Azure OpenAI", Endpoint = _config["AiOrchestrator:Endpoint"], Manage = "/aimodels" }, _config["AiOrchestrator:Endpoint"], anyResponse: true));
        Add("ai", HttpCheck(new PlatformService { Id = "azure-openai", Name = "Azure OpenAI", Role = "Embeddings, web search answers", Product = "Azure OpenAI",
            Endpoint = _config["AzureOpenAI:Endpoint"] ?? _config["ExternalSearch:Endpoint"], Manage = "/aimodels" }, _config["AzureOpenAI:Endpoint"] ?? _config["ExternalSearch:Endpoint"], anyResponse: true));

        await Task.WhenAll(tasks.Select(t => t.Task));
        var groups = new List<PlatformGroup>
        {
            new() { Id = "core", Name = "Core platform", Description = "Databases and services every module relies on." },
            new() { Id = "decisioniq", Name = "DecisionIQ", Description = "Optimisation: the solver service, solvers and the engines that read Iceberg data." },
            new() { Id = "collabiq", Name = "CollabIQ", Description = "Mail, calendars and video meetings." },
            new() { Id = "workiq", Name = "WorkIQ", Description = "Where documents are stored and indexed." },
            new() { Id = "ai", Name = "PulseIQ & AI", Description = "AI model endpoints behind PulseIQ and the agents." },
        };
        foreach (var (g, t) in tasks) groups.First(x => x.Id == g).Services.Add(t.Result);
        return groups;
    }
}
