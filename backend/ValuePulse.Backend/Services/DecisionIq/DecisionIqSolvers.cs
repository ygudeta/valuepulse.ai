using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.DecisionIq;

public sealed class SolverSettingsDto
{
    [JsonPropertyName("solvers")] public List<CatalogItemDto> Solvers { get; set; } = new();
    [JsonPropertyName("gurobi")] public GurobiSettingsDto Gurobi { get; set; } = new();
    [JsonPropertyName("cuoptUrl")] public string? CuoptUrl { get; set; }
    [JsonPropertyName("canManage")] public bool CanManage { get; set; }
    /// <summary>cuOpt as a Databricks serverless GPU job: the connection whose workspace runs it, and the GPU</summary>
    [JsonPropertyName("cuoptDatabricksConnectionId")] public long? CuoptDatabricksConnectionId { get; set; }
    [JsonPropertyName("cuoptAccelerator")] public string CuoptAccelerator { get; set; } = "GPU_1xA10";
    [JsonPropertyName("databricksConnections")] public List<ConnectionChoice> DatabricksConnections { get; set; } = new();
}

public sealed class ConnectionChoice
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("host")] public string? Host { get; set; }
}

public sealed class GurobiSettingsDto
{
    [JsonPropertyName("configured")] public bool Configured { get; set; }
    /// <summary>What the licence is, never its secret: kind (WLS, token server…) and the licence id.</summary>
    [JsonPropertyName("summary")] public string? Summary { get; set; }
    [JsonPropertyName("fileName")] public string? FileName { get; set; }
    [JsonPropertyName("uploadedBy")] public string? UploadedBy { get; set; }
    [JsonPropertyName("uploadedAt")] public DateTime? UploadedAt { get; set; }
}

public sealed class SolverSettingsRequest
{
    /// <summary>gurobi.lic contents (text); empty string with removeGurobi=true deletes it</summary>
    [JsonPropertyName("gurobiLicense")] public string? GurobiLicense { get; set; }
    [JsonPropertyName("gurobiFileName")] public string? GurobiFileName { get; set; }
    [JsonPropertyName("removeGurobi")] public bool RemoveGurobi { get; set; }
    [JsonPropertyName("cuoptUrl")] public string? CuoptUrl { get; set; }
    /// <summary>0 clears it</summary>
    [JsonPropertyName("cuoptDatabricksConnectionId")] public long? CuoptDatabricksConnectionId { get; set; }
    [JsonPropertyName("cuoptAccelerator")] public string? CuoptAccelerator { get; set; }
}

/// <summary>
/// The company's solver set-up for DecisionIQ: which solvers the DecisionIQ service can run, the Gurobi licence
/// (stored encrypted, sent to the service only for a solve, never returned) and the cuOpt server address.
/// </summary>
public sealed class DecisionIqSolvers
{
    private const string Collection = "DecisionIqSettings";
    private static bool _ready;
    private readonly ArangoGraphService _arango;
    private readonly DecisionIqClient _client;
    private readonly ICurrentUserContext _user;
    private readonly IDataProtector _protector;
    private readonly ILogger<DecisionIqSolvers> _log;
    private readonly ValuePulse.Backend.Repository.AppDbContext _db;

    public DecisionIqSolvers(ArangoGraphService arango, DecisionIqClient client, ICurrentUserContext user, IDataProtectionProvider protection, ILogger<DecisionIqSolvers> log,
        ValuePulse.Backend.Repository.AppDbContext db)
    { _arango = arango; _client = client; _user = user; _protector = protection.CreateProtector("DecisionIQ.Solvers.v1"); _log = log; _db = db; }

    private static readonly string[] Accelerators = { "GPU_1xA10", "GPU_1xH100" };

    private sealed class Doc
    {
        [JsonPropertyName("_key")] public string Key { get; set; } = "";
        [JsonPropertyName("gurobi")] public string? Gurobi { get; set; }
        [JsonPropertyName("gurobiSummary")] public string? GurobiSummary { get; set; }
        [JsonPropertyName("gurobiFileName")] public string? GurobiFileName { get; set; }
        [JsonPropertyName("gurobiBy")] public string? GurobiBy { get; set; }
        [JsonPropertyName("gurobiAt")] public DateTime? GurobiAt { get; set; }
        [JsonPropertyName("cuoptUrl")] public string? CuoptUrl { get; set; }
        [JsonPropertyName("cuoptDbxConnection")] public long? CuoptDbxConnection { get; set; }
        [JsonPropertyName("cuoptAccelerator")] public string? CuoptAccelerator { get; set; }
    }

    private async Task<Doc> LoadAsync()
    {
        if (!_ready)
        {
            try { await _arango.CreateCollectionAsync(Collection); } catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
            _ready = true;
        }
        var key = _user.CompanyId.ToString();
        var docs = await _arango.QueryAsync<Doc>("FOR d IN @@c FILTER d._key == @k RETURN d", new Dictionary<string, object> { { "@c", Collection }, { "k", key } });
        return docs.FirstOrDefault() ?? new Doc { Key = key };
    }

    /// <summary>What the DecisionIQ service gets with a solve: the licence text and the cuOpt server.</summary>
    public async Task<JsonObject> ConfigAsync()
    {
        var d = await LoadAsync();
        var cfg = new JsonObject();
        if (!string.IsNullOrEmpty(d.Gurobi))
            try { cfg["gurobi"] = new JsonObject { ["license"] = _protector.Unprotect(d.Gurobi) }; }
            catch (Exception ex) { _log.LogWarning(ex, "Gurobi licence of company {Company} could not be read", _user.CompanyId); }
        if (!string.IsNullOrWhiteSpace(d.CuoptUrl)) cfg["cuopt"] = new JsonObject { ["url"] = d.CuoptUrl };
        // cuOpt on Databricks: the workspace and token of the chosen connection, read only for a solve
        if (d.CuoptDbxConnection is long cid)
        {
            var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == cid && x.CompanyId == _user.CompanyId);
            var host = c?.Resource?.Host;
            var token = c?.Auth?.Credentials?.Password;
            if (!string.IsNullOrWhiteSpace(host) && !string.IsNullOrWhiteSpace(token))
                cfg["cuopt_databricks"] = new JsonObject { ["host"] = host, ["token"] = token, ["accelerator"] = d.CuoptAccelerator ?? "GPU_1xA10" };
        }
        return cfg;
    }

    /// <summary>The solver choice: each solver with whether it can run now (and why not), plus "compare all".</summary>
    public async Task<List<CatalogItemDto>> CatalogAsync(CancellationToken ct)
    {
        var list = new List<CatalogItemDto>();
        try
        {
            var rows = await _client.PostAsync("solvers", new JsonObject { ["config"] = await ConfigAsync() }, ct);
            foreach (var r in rows.EnumerateArray())
            {
                var ok = r.GetProperty("available").GetBoolean();
                var version = r.TryGetProperty("version", out var v) ? v.GetString() : "";
                list.Add(new CatalogItemDto
                {
                    Id = r.GetProperty("id").GetString()!, Available = ok, Label = r.GetProperty("label").GetString()!,
                    Description = ok ? Describe(r.GetProperty("id").GetString()!) + (string.IsNullOrEmpty(version) ? "" : $" Version {version}.")
                                     : r.GetProperty("reason").GetString() ?? "Not available.",
                });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "DecisionIQ solver list unavailable");
            list.Add(new CatalogItemDto { Id = DecisionIqCatalog.DefaultSolver, Available = true, Label = "HiGHS", Description = Describe("highs") });
        }
        var n = list.Count(x => x.Available);
        list.Add(new CatalogItemDto
        {
            Id = "compare", Available = n > 1, Label = "Compare all solvers",
            Description = n > 1 ? $"Runs the same model on all {n} available solvers, keeps the best plan (proven optimum, then best objective, then fastest) and shows each solver's result."
                                : "Needs at least two available solvers.",
        });
        return list;
    }

    private static string Describe(string id) => id switch
    {
        "highs" => "Open-source LP/MIP solver (MIT), modelled with PuLP.",
        "scip" => "Google OR-Tools with the SCIP branch-and-cut MIP solver (GLOP for pure LPs).",
        "cpsat" => "Google OR-Tools CP-SAT: constraint programming with SAT; for models whose variables are all integer.",
        "cbc" => "COIN-OR Branch and Cut (open source), bundled with PuLP.",
        "gurobi" => "Commercial MIP solver, with your company's licence.",
        "cuopt" => "NVIDIA cuOpt GPU solver on your cuOpt server.",
        "cuopt_dbx" => "NVIDIA cuOpt as a serverless GPU job in your Databricks workspace. The GPU solve takes seconds; starting the job and installing cuOpt adds about 2 to 7 minutes per run.",
        _ => "",
    };

    public async Task<SolverSettingsDto> GetAsync(bool canManage, CancellationToken ct)
    {
        var d = await LoadAsync();
        var dbx = await _db.Connections.AsNoTracking().Where(c => c.CompanyId == _user.CompanyId && c.PlatformName != null && c.PlatformName.ToLower() == "databricks")
            .OrderBy(c => c.Name).ToListAsync(ct);
        return new SolverSettingsDto
        {
            Solvers = await CatalogAsync(ct), CuoptUrl = d.CuoptUrl, CanManage = canManage,
            CuoptDatabricksConnectionId = d.CuoptDbxConnection, CuoptAccelerator = d.CuoptAccelerator ?? "GPU_1xA10",
            DatabricksConnections = dbx.Select(c => new ConnectionChoice { Id = c.Id, Name = c.Name ?? $"Connection {c.Id}", Host = c.Resource?.Host }).ToList(),
            Gurobi = new GurobiSettingsDto { Configured = !string.IsNullOrEmpty(d.Gurobi), Summary = d.GurobiSummary, FileName = d.GurobiFileName, UploadedBy = d.GurobiBy, UploadedAt = d.GurobiAt },
        };
    }

    public async Task<SolverSettingsDto> SaveAsync(SolverSettingsRequest req, string? who, CancellationToken ct)
    {
        var d = await LoadAsync();
        if (req.RemoveGurobi) { d.Gurobi = null; d.GurobiSummary = null; d.GurobiFileName = null; d.GurobiBy = null; d.GurobiAt = null; }
        else if (!string.IsNullOrWhiteSpace(req.GurobiLicense))
        {
            var text = req.GurobiLicense.Trim();
            if (text.Length > 20_000) throw new DecisionIqException(400, "That doesn't look like a Gurobi licence file (too large).");
            string? Val(string k) => Regex.Match(text, $@"^\s*{k}\s*=\s*""?([^""\r\n]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value.Trim() : null;
            var kind = Val("WLSACCESSID") != null ? "Web License Service (WLS)" : Val("TOKENSERVER") != null ? "Token server" : Val("CSMANAGER") != null ? "Cluster manager"
                : Val("CLOUDACCESSID") != null ? "Gurobi Cloud" : null;
            if (kind == null)
                throw new DecisionIqException(400, "Use a WLS licence (WLSACCESSID, WLSSECRET, LICENSEID) or a token/compute server licence. Node-locked licences are tied to one machine and can't run in the DecisionIQ service.");
            if (kind.StartsWith("Web") && (Val("WLSSECRET") == null || Val("LICENSEID") == null))
                throw new DecisionIqException(400, "The WLS licence needs WLSACCESSID, WLSSECRET and LICENSEID.");
            d.Gurobi = _protector.Protect(text);
            d.GurobiSummary = kind + (Val("LICENSEID") is { } id ? $" · licence {id}" : "") + (Val("TOKENSERVER") is { } ts ? $" · {ts}" : "");
            d.GurobiFileName = string.IsNullOrWhiteSpace(req.GurobiFileName) ? "gurobi.lic" : Path.GetFileName(req.GurobiFileName);
            d.GurobiBy = who;
            d.GurobiAt = DateTime.UtcNow;
        }
        if (req.CuoptUrl != null)
        {
            var url = req.CuoptUrl.Trim();
            if (url.Length > 0 && !Regex.IsMatch(url, @"^(https?://)?[A-Za-z0-9.\-]+(:\d{2,5})?/?$"))
                throw new DecisionIqException(400, "Use the cuOpt server's address, e.g. http://gpu-box:5000.");
            d.CuoptUrl = url.Length == 0 ? null : url;
        }
        if (req.CuoptDatabricksConnectionId is long dc)
        {
            if (dc == 0) d.CuoptDbxConnection = null;
            else
            {
                var c = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == dc && x.CompanyId == _user.CompanyId, ct)
                        ?? throw new DecisionIqException(404, "That connection doesn't exist.");
                if (!string.Equals(c.PlatformName, "databricks", StringComparison.OrdinalIgnoreCase))
                    throw new DecisionIqException(400, "Pick a Databricks connection: cuOpt runs as a serverless GPU job in its workspace.");
                d.CuoptDbxConnection = dc;
            }
        }
        if (req.CuoptAccelerator != null)
        {
            if (!Accelerators.Contains(req.CuoptAccelerator)) throw new DecisionIqException(400, "Use GPU_1xA10 or GPU_1xH100 (Databricks serverless GPUs).");
            d.CuoptAccelerator = req.CuoptAccelerator;
        }
        await _arango.UpsertVertexAsync(Collection, d.Key, d);
        await _arango.QueryAsync<object>("UPDATE { _key: @k } WITH { gurobi: @g, gurobiSummary: @s, gurobiFileName: @f, gurobiBy: @b, gurobiAt: @a, cuoptUrl: @u, cuoptDbxConnection: @x, cuoptAccelerator: @acc } IN @@c OPTIONS { keepNull: true }",
            new Dictionary<string, object> { { "@c", Collection }, { "k", d.Key }, { "g", d.Gurobi! }, { "s", d.GurobiSummary! }, { "f", d.GurobiFileName! }, { "b", d.GurobiBy! }, { "a", d.GurobiAt! }, { "u", d.CuoptUrl! }, { "x", d.CuoptDbxConnection! }, { "acc", d.CuoptAccelerator! } });
        _log.LogInformation("DecisionIQ solver settings changed by {User} (gurobi: {G}, cuopt: {C})", _user.UserId, d.Gurobi != null, d.CuoptUrl != null);
        return await GetAsync(true, ct);
    }
}
