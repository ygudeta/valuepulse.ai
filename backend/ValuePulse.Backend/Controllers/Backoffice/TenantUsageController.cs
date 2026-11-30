using System.Data.Common;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Controllers.Backoffice;

/// <summary>
/// Provider view across every tenant (back-office administrators only): what each organisation has (people,
/// integrations, connections by platform, connected apps, data products, dashboards, saved queries, scenarios, files and
/// storage) and what it used in a period (active people, query runs and rows, chat questions, MCP and API calls, AI
/// requests, tokens and estimated cost). The CSV is one row per tenant for the period: the basis for chargeback.
/// AI cost is the recorded cost, or tokens × the model catalogue's list price when none was recorded.
/// </summary>
[ApiController]
[Route("bo/usage")]
[Authorize(Policy = "BackofficeAdmin")]
public sealed class TenantUsageController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ArangoGraphService _graph;
    private readonly AiLocalModelCatalog _catalog;
    private readonly ILogger<TenantUsageController> _log;

    public TenantUsageController(AppDbContext db, ArangoGraphService graph, AiLocalModelCatalog catalog, ILogger<TenantUsageController> log)
    {
        _db = db;
        _graph = graph;
        _catalog = catalog;
        _log = log;
    }

    public sealed class TenantUsage
    {
        public long CompanyId { get; set; }
        public string Name { get; set; } = "";
        public string Status { get; set; } = "";
        public DateTime Created { get; set; }
        public Guid? BackofficeId { get; set; }
        // what it has (now)
        public int People { get; set; }
        public int Integrations { get; set; }
        public int Connections { get; set; }
        public Dictionary<string, int> ConnectionsByPlatform { get; set; } = new();
        public int ConnectedApps { get; set; }
        public int DataProducts { get; set; }
        public int Products360 { get; set; }
        public int Dashboards { get; set; }
        public int SavedQueries { get; set; }
        public int Scenarios { get; set; }
        public int Files { get; set; }
        public long StorageBytes { get; set; }
        // what it used (in the period)
        public int ActivePeople { get; set; }
        public int QueryRuns { get; set; }
        public long RowsReturned { get; set; }
        public int ChatQuestions { get; set; }
        public int McpCalls { get; set; }
        public int ApiCalls { get; set; }
        public int AiRequests { get; set; }
        public long AiTokens { get; set; }
        public decimal AiCost { get; set; }
        public DateTime? LastActive { get; set; }
    }

    private (DateTime From, DateTime To) Period(DateTime? from, DateTime? to)
    {
        var now = DateTime.UtcNow;
        var f = from?.ToUniversalTime() ?? new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var t = to?.ToUniversalTime() ?? now;
        if (t <= f) t = f.AddDays(1);
        return (DateTime.SpecifyKind(f, DateTimeKind.Utc), DateTime.SpecifyKind(t, DateTimeKind.Utc));
    }

    /// <summary>Every tenant with its inventory and its usage in [from, to) (default: this month so far), plus totals.</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
    {
        var (f, t) = Period(from, to);
        var rows = await CollectAsync(f, t, ct);
        var total = new TenantUsage { Name = "All tenants" };
        foreach (var r in rows)
        {
            total.People += r.People; total.Integrations += r.Integrations; total.Connections += r.Connections; total.ConnectedApps += r.ConnectedApps;
            total.DataProducts += r.DataProducts; total.Products360 += r.Products360; total.Dashboards += r.Dashboards; total.SavedQueries += r.SavedQueries;
            total.Scenarios += r.Scenarios; total.Files += r.Files; total.StorageBytes += r.StorageBytes; total.ActivePeople += r.ActivePeople;
            total.QueryRuns += r.QueryRuns; total.RowsReturned += r.RowsReturned; total.ChatQuestions += r.ChatQuestions; total.McpCalls += r.McpCalls;
            total.ApiCalls += r.ApiCalls; total.AiRequests += r.AiRequests; total.AiTokens += r.AiTokens; total.AiCost += r.AiCost;
            foreach (var (k, v) in r.ConnectionsByPlatform) total.ConnectionsByPlatform[k] = total.ConnectionsByPlatform.GetValueOrDefault(k) + v;
            if (r.LastActive > total.LastActive || total.LastActive == null) total.LastActive = r.LastActive;
        }
        return Ok(new { from = f, to = t, tenants = rows, total });
    }

    /// <summary>One row per tenant for the period, for chargeback (UTF-8 with BOM so spreadsheets read it).</summary>
    [HttpGet("csv")]
    public async Task<IActionResult> Csv([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
    {
        var (f, t) = Period(from, to);
        var rows = await CollectAsync(f, t, ct);
        var inv = CultureInfo.InvariantCulture;
        static string Q(string? s) => s == null ? "" : s.Contains(',') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        var sb = new StringBuilder();
        sb.AppendLine("period_from,period_to,company_id,organisation,status,people,active_people,integrations,connections,connections_by_platform,connected_apps,data_products,products_360,dashboards,saved_queries,scenarios,files,storage_gb,query_runs,rows_returned,chat_questions,mcp_calls,api_calls,ai_requests,ai_tokens,ai_cost_usd");
        foreach (var r in rows)
            sb.AppendLine(string.Join(",",
                f.ToString("yyyy-MM-dd", inv), t.ToString("yyyy-MM-dd", inv), r.CompanyId.ToString(inv), Q(r.Name), Q(r.Status),
                r.People, r.ActivePeople, r.Integrations, r.Connections, Q(string.Join("; ", r.ConnectionsByPlatform.OrderByDescending(x => x.Value).Select(x => $"{x.Key} {x.Value}"))),
                r.ConnectedApps, r.DataProducts, r.Products360, r.Dashboards, r.SavedQueries, r.Scenarios, r.Files,
                (r.StorageBytes / 1_073_741_824d).ToString("0.###", inv), r.QueryRuns, r.RowsReturned, r.ChatQuestions, r.McpCalls, r.ApiCalls,
                r.AiRequests, r.AiTokens, r.AiCost.ToString("0.00", inv)));
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"tenant-usage-{f:yyyy-MM-dd}-to-{t:yyyy-MM-dd}.csv");
    }

    private async Task<List<TenantUsage>> CollectAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        // every real tenant shows up in Companies too, linked to a back-office record
        await BackofficeLink.EnsureAsync(_db, ct);
        var companies = await _db.Companies.AsNoTracking().OrderBy(c => c.Id).Select(c => new { c.Id, c.Name, c.Status, c.CreatedDate }).ToListAsync(ct);
        var bo = await _db.BOCompanies.AsNoTracking().Where(b => b.RealCompanyId != null).ToDictionaryAsync(b => b.RealCompanyId!.Value, b => b.Id, ct);
        var map = companies.ToDictionary(c => c.Id, c => new TenantUsage
        {
            CompanyId = c.Id, Name = c.Name, Status = c.Status ?? "active", Created = c.CreatedDate, BackofficeId = bo.TryGetValue(c.Id, out var g) ? g : null,
        });

        var conn = _db.Database.GetDbConnection();
        var opened = conn.State != System.Data.ConnectionState.Open;
        if (opened) await conn.OpenAsync(ct);
        try
        {
            async Task Each(string sql, Action<TenantUsage, DbDataReader> apply, bool period = false)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                if (period)
                {
                    var p1 = cmd.CreateParameter(); p1.ParameterName = "f"; p1.Value = from; cmd.Parameters.Add(p1);
                    var p2 = cmd.CreateParameter(); p2.ParameterName = "t"; p2.Value = to; cmd.Parameters.Add(p2);
                }
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    if (map.TryGetValue(r.GetInt64(0), out var u)) apply(u, r);
            }
            static long L(DbDataReader r, int i) => r.IsDBNull(i) ? 0 : Convert.ToInt64(r.GetValue(i));

            await Each(@"SELECT ""CompanyId"", count(*) FILTER (WHERE ""Kind"" = 'person'), count(*) FILTER (WHERE ""Kind"" = 'service')
                         FROM ""Users"" WHERE ""Status"" <> 'deleted' GROUP BY 1", (u, r) => { u.People = (int)L(r, 1); u.Integrations = (int)L(r, 2); });
            await Each(@"SELECT ""CompanyId"", coalesce(nullif(""PlatformName"", ''), ""Type"", 'other'), count(*) FROM ""Connections""
                         WHERE ""Status"" <> 'deleted' GROUP BY 1, 2", (u, r) => { var n = (int)L(r, 2); u.Connections += n; u.ConnectionsByPlatform[r.GetString(1)] = n; });
            await Each(@"SELECT ""CompanyId"", count(*) FROM ""UserConnectors"" GROUP BY 1", (u, r) => u.ConnectedApps = (int)L(r, 1));
            await Each(@"SELECT ""CompanyId"", count(*), count(*) FILTER (WHERE ""Kit"" = '360') FROM ""Products"" WHERE ""Status"" <> 'deleted' GROUP BY 1",
                (u, r) => { u.DataProducts = (int)L(r, 1); u.Products360 = (int)L(r, 2); });
            await Each(@"SELECT ""CompanyId"", count(*) FROM ""Explorers"" GROUP BY 1", (u, r) => u.SavedQueries = (int)L(r, 1));
            await Each(@"SELECT ""CompanyId"", count(*) FILTER (WHERE ""Kind"" <> 'folder'), coalesce(sum(""Size""), 0) FROM ""WorkIqFiles""
                         WHERE ""TrashedAt"" IS NULL GROUP BY 1", (u, r) => { u.Files = (int)L(r, 1); u.StorageBytes = L(r, 2); });

            // usage in the period, from the audit trail
            await Each(@"SELECT e.""CompanyId"",
                           count(DISTINCT e.""UserId"") FILTER (WHERE u.""Kind"" = 'person' AND u.""Status"" <> 'deleted'),
                           count(*) FILTER (WHERE e.""Action"" = 'query.run'),
                           coalesce(sum(e.""Rows"") FILTER (WHERE e.""Action"" = 'query.run'), 0),
                           count(*) FILTER (WHERE e.""Action"" = 'chat.ask'),
                           count(*) FILTER (WHERE e.""Action"" LIKE 'mcp.%'),
                           count(*) FILTER (WHERE e.""Channel"" = 'api'),
                           max(e.""AtUtc"")
                         FROM ""AccessEvents"" e LEFT JOIN ""Users"" u ON u.""Id"" = e.""UserId""
                         WHERE e.""AtUtc"" >= @f AND e.""AtUtc"" < @t GROUP BY 1",
                (u, r) =>
                {
                    u.ActivePeople = (int)L(r, 1); u.QueryRuns = (int)L(r, 2); u.RowsReturned = L(r, 3); u.ChatQuestions = (int)L(r, 4);
                    u.McpCalls = (int)L(r, 5); u.ApiCalls = (int)L(r, 6); u.LastActive = r.IsDBNull(7) ? null : DateTime.SpecifyKind(r.GetDateTime(7), DateTimeKind.Utc);
                }, period: true);

            // AI: per model, so each is priced at its own list price
            var prices = new Dictionary<string, (decimal In, decimal Out, decimal Cache)?>();
            await Each(@"SELECT ""CompanyId"", ""ProviderId"", ""ModelId"", count(*), coalesce(sum(""InputTokens""), 0), coalesce(sum(""OutputTokens""), 0),
                           coalesce(sum(""CacheReadTokens""), 0), coalesce(sum(""TotalTokens""), 0), coalesce(sum(""EstimatedTotalCost""), 0)
                         FROM ""AiUsageRecords"" WHERE ""CreatedAt"" >= @f AND ""CreatedAt"" < @t GROUP BY 1, 2, 3",
                (u, r) =>
                {
                    var provider = r.IsDBNull(1) ? "" : r.GetString(1);
                    var model = r.IsDBNull(2) ? "" : r.GetString(2);
                    long input = L(r, 4), output = L(r, 5), cache = L(r, 6), total = L(r, 7);
                    var recorded = r.IsDBNull(8) ? 0 : Convert.ToDecimal(r.GetValue(8));
                    u.AiRequests += (int)L(r, 3);
                    u.AiTokens += total > 0 ? total : input + output;
                    if (recorded > 0) { u.AiCost += recorded; return; }
                    var key = provider + "|" + model;
                    if (!prices.TryGetValue(key, out var price))
                    {
                        var c = (_catalog.TryGetModel(provider, model) ?? _catalog.TryGetModel(model))?.Costs;
                        prices[key] = price = c == null ? null : ((decimal)c.Input, (decimal)c.Output, (decimal)(c.Cache ?? c.Input));
                    }
                    if (price is { } p)
                        u.AiCost += (Math.Max(0, input - cache) * p.In + cache * p.Cache + output * p.Out) / 1_000_000m;
                }, period: true);
        }
        finally
        {
            if (opened) await conn.CloseAsync();
        }

        // graph: dashboards and DecisionIQ scenarios
        try
        {
            foreach (var x in await _graph.QueryAsync<GraphCount>("FOR b IN Board COLLECT co = b.companyId WITH COUNT INTO n RETURN { companyId: co, n }", new Dictionary<string, object>()))
                if (x.CompanyId != null && map.TryGetValue(x.CompanyId.Value, out var u)) u.Dashboards = x.N;
            foreach (var x in await _graph.QueryAsync<GraphCount>("FOR s IN DecisionScenario COLLECT co = s.companyId WITH COUNT INTO n RETURN { companyId: co, n }", new Dictionary<string, object>()))
                if (x.CompanyId != null && map.TryGetValue(x.CompanyId.Value, out var u)) u.Scenarios = x.N;
        }
        catch (Exception ex) { _log.LogWarning(ex, "Tenant usage: graph counts failed"); }

        foreach (var u in map.Values) u.AiCost = Math.Round(u.AiCost, 2);
        return map.Values.OrderBy(u => u.CompanyId).ToList();
    }

    private sealed class GraphCount
    {
        public long? CompanyId { get; set; }
        public int N { get; set; }
    }
}

/// <summary>
/// The back office lists organisations from its own records; tenants created outside it (the first company, sign-up,
/// tests) had none and didn't appear. This links each real company to a back-office record (custodian = its first
/// superadmin, else its first person).
/// </summary>
public static class BackofficeLink
{
    public static async Task EnsureAsync(AppDbContext db, CancellationToken ct)
    {
        var linked = await db.BOCompanies.Where(b => b.RealCompanyId != null).Select(b => b.RealCompanyId!.Value).ToListAsync(ct);
        var missing = await db.Companies.Where(c => !linked.Contains(c.Id)).ToListAsync(ct);
        if (missing.Count == 0) return;
        foreach (var c in missing)
        {
            var people = await db.Users.AsNoTracking().Where(u => u.CompanyId == c.Id && u.Kind == "person" && u.Status != "deleted")
                .Select(u => new { u.Id, u.Name, u.Email, Role = db.Roles.Where(r => r.Id == u.RoleId).Select(r => r.Name).FirstOrDefault() })
                .OrderBy(u => u.Id).ToListAsync(ct);
            var custodian = people.FirstOrDefault(p => (p.Role ?? "").Equals("superadmin", StringComparison.OrdinalIgnoreCase)) ?? people.FirstOrDefault();
            db.BOCompanies.Add(new BOCompany
            {
                Id = Guid.NewGuid(),
                Name = c.Name,
                Email = c.Email ?? custodian?.Email ?? "",
                Phone = c.Phone ?? "",
                Status = string.Equals(c.Status, "disabled", StringComparison.OrdinalIgnoreCase) ? "disabled" : "active",
                Note = c.Note,
                CreatedDate = c.CreatedDate,
                RealCompanyId = c.Id,
                Custodian = new BOCustodian { Name = custodian?.Name ?? "", Email = custodian?.Email ?? "", Phone = "" },
            });
        }
        await db.SaveChangesAsync(ct);
    }
}
