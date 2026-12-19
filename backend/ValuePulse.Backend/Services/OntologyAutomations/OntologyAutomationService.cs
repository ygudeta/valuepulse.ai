using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.API.Services.OntologyActions;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.OntologyAutomations;

/// <summary>
/// A monitor on the ontology (Palantir Automate / Fabric Activator style): on a schedule, read one number from an
/// entity's rows ("count of Flights where cancellation_code = B and flight_date = today"), compare it with a threshold
/// and, when the condition becomes true, email the people to tell and optionally propose an action on the matching
/// rows (which then goes through the action's normal approval).
/// </summary>
public sealed class OntologyAutomationDoc : ArangoVertex
{
    [JsonPropertyName("productId")] public string ProductId { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("entityId")] public string EntityId { get; set; } = "";
    [JsonPropertyName("entityName")] public string? EntityName { get; set; }
    /// <summary>Which rows count. Date values may be relative: "today", "today-1", "today+7".</summary>
    [JsonPropertyName("filters")] public List<RowFilter> Filters { get; set; } = new();
    /// <summary>count | count_distinct | sum | avg | min | max</summary>
    [JsonPropertyName("measure")] public string Measure { get; set; } = "count";
    [JsonPropertyName("column")] public string? Column { get; set; }
    /// <summary>&gt; &gt;= &lt; &lt;= = !=</summary>
    [JsonPropertyName("op")] public string Op { get; set; } = ">";
    [JsonPropertyName("threshold")] public double Threshold { get; set; }
    [JsonPropertyName("everyMinutes")] public int EveryMinutes { get; set; } = 60;
    /// <summary>change: tell once when the condition becomes true (and again after it cleared); always: on every run while true.</summary>
    [JsonPropertyName("mode")] public string Mode { get; set; } = "change";
    /// <summary>User ids to email (the creator when empty).</summary>
    [JsonPropertyName("notify")] public List<long> Notify { get; set; } = new();
    /// <summary>Optional: propose this ontology action on each matching row (up to <see cref="MaxProposals"/>).</summary>
    [JsonPropertyName("actionId")] public string? ActionId { get; set; }
    [JsonPropertyName("actionValues")] public Dictionary<string, string?>? ActionValues { get; set; }
    [JsonPropertyName("createdById")] public long CreatedById { get; set; }
    [JsonPropertyName("createdBy")] public string? CreatedBy { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("lastRunAt")] public DateTime? LastRunAt { get; set; }
    [JsonPropertyName("lastValue")] public double? LastValue { get; set; }
    [JsonPropertyName("lastFiredAt")] public DateTime? LastFiredAt { get; set; }
    /// <summary>ok | firing | error</summary>
    [JsonPropertyName("state")] public string? State { get; set; }
    [JsonPropertyName("lastError")] public string? LastError { get; set; }
}

public sealed class OntologyAutomationRunDoc : ArangoVertex
{
    [JsonPropertyName("automationId")] public string AutomationId { get; set; } = "";
    [JsonPropertyName("productId")] public string ProductId { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("at")] public DateTime At { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("trigger")] public string Trigger { get; set; } = "schedule";
    [JsonPropertyName("value")] public double? Value { get; set; }
    [JsonPropertyName("rows")] public long? Rows { get; set; }
    [JsonPropertyName("met")] public bool Met { get; set; }
    [JsonPropertyName("fired")] public bool Fired { get; set; }
    [JsonPropertyName("condition")] public string? Condition { get; set; }
    [JsonPropertyName("sql")] public string? Sql { get; set; }
    [JsonPropertyName("sample")] public List<Dictionary<string, object?>> Sample { get; set; } = new();
    [JsonPropertyName("notified")] public List<string> Notified { get; set; } = new();
    [JsonPropertyName("proposed")] public List<string> Proposed { get; set; } = new();
    [JsonPropertyName("durationMs")] public long DurationMs { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
}

/// <summary>What the editor sends: the automation's settings (no stored state).</summary>
public sealed class OntologyAutomationInput
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("entityId")] public string? EntityId { get; set; }
    [JsonPropertyName("filters")] public List<RowFilter>? Filters { get; set; }
    [JsonPropertyName("measure")] public string? Measure { get; set; }
    [JsonPropertyName("column")] public string? Column { get; set; }
    [JsonPropertyName("op")] public string? Op { get; set; }
    [JsonPropertyName("threshold")] public double Threshold { get; set; }
    [JsonPropertyName("everyMinutes")] public int EveryMinutes { get; set; } = 60;
    [JsonPropertyName("mode")] public string? Mode { get; set; }
    [JsonPropertyName("notify")] public List<long>? Notify { get; set; }
    [JsonPropertyName("actionId")] public string? ActionId { get; set; }
    [JsonPropertyName("actionValues")] public Dictionary<string, string?>? ActionValues { get; set; }

    internal OntologyAutomationDoc ToDoc() => new()
    {
        Name = Name ?? "", Description = Description, Enabled = Enabled, EntityId = EntityId ?? "", Filters = Filters ?? new(),
        Measure = Measure ?? "count", Column = Column, Op = Op ?? ">", Threshold = Threshold, EveryMinutes = EveryMinutes,
        Mode = Mode ?? "change", Notify = Notify ?? new(), ActionId = ActionId, ActionValues = ActionValues,
    };
}

public sealed class AutomationException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public sealed class OntologyAutomationService
{
    public const string Collection = "OntologyAutomation";
    public const string RunCollection = "OntologyAutomationRun";
    public const int MaxProposals = 20;
    public const int SampleSize = 10;
    private static readonly HashSet<string> Ops = new() { ">", ">=", "<", "<=", "=", "!=" };
    private static readonly int[] Intervals = { 5, 15, 30, 60, 180, 360, 720, 1440 };
    private static readonly Regex Relative = new(@"^\s*today\s*(?:([+-])\s*(\d{1,4}))?\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static bool _ready;

    private readonly ArangoGraphService _arango;
    private readonly AppDbContext _db;
    private readonly IOntologyGraphExplorerService _data;
    private readonly ICurrentUserContext _user;
    private readonly CollabMailService _mail;
    private readonly IServiceScopeFactory _scopes;
    private readonly IServiceProvider _services;
    private readonly IConfiguration _cfg;
    private readonly ILogger<OntologyAutomationService> _log;

    public OntologyAutomationService(ArangoGraphService arango, AppDbContext db, IOntologyGraphExplorerService data, ICurrentUserContext user,
        CollabMailService mail, IServiceScopeFactory scopes, IServiceProvider services, IConfiguration cfg, ILogger<OntologyAutomationService> log)
    {
        _services = services; _arango = arango; _db = db; _data = data; _user = user; _mail = mail; _scopes = scopes; _cfg = cfg; _log = log;
    }

    // ---------------------------------------------------------------- read / write

    public async Task<object> ListAsync(long productId, CancellationToken ct)
    {
        await EnsureAsync();
        var p = productId.ToString();
        var items = await _arango.QueryAsync<OntologyAutomationDoc>(
            "FOR a IN @@c FILTER a.productId == @p AND a.companyId == @co SORT a.name RETURN a",
            new Dictionary<string, object> { { "@c", Collection }, { "p", p }, { "co", _user.CompanyId } });
        var runs = await _arango.QueryAsync<OntologyAutomationRunDoc>(
            "FOR r IN @@c FILTER r.productId == @p AND r.companyId == @co SORT r.at DESC LIMIT 100 RETURN r",
            new Dictionary<string, object> { { "@c", RunCollection }, { "p", p }, { "co", _user.CompanyId } });
        return new { automations = items, runs };
    }

    public async Task<OntologyAutomationDoc> SaveAsync(long productId, string? key, OntologyAutomationInput body, CancellationToken ct)
    {
        var input = body.ToDoc();
        await EnsureAsync();
        await RequireOwnerAsync(productId, ct);
        OntologyAutomationDoc doc;
        if (!string.IsNullOrEmpty(key))
        {
            doc = await LoadAsync(productId, key);
        }
        else
        {
            var who = await NameAsync(_user.UserId, ct);
            doc = new OntologyAutomationDoc
            {
                Key = Guid.NewGuid().ToString("N")[..16], ProductId = productId.ToString(), CompanyId = _user.CompanyId,
                CreatedById = _user.UserId, CreatedBy = who,
            };
        }
        doc.Name = (input.Name ?? "").Trim();
        if (doc.Name.Length == 0) throw new AutomationException(400, "Give the automation a name.");
        if (doc.Name.Length > 120) doc.Name = doc.Name[..120];
        doc.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        doc.Enabled = input.Enabled;
        doc.EntityId = input.EntityId;
        doc.Filters = input.Filters ?? new();
        doc.Measure = (input.Measure ?? "count").Trim().ToLowerInvariant();
        doc.Column = string.IsNullOrWhiteSpace(input.Column) ? null : input.Column.Trim();
        doc.Op = (input.Op ?? ">").Trim();
        doc.Threshold = input.Threshold;
        doc.EveryMinutes = Intervals.Contains(input.EveryMinutes) ? input.EveryMinutes : 60;
        doc.Mode = input.Mode == "always" ? "always" : "change";
        doc.Notify = (input.Notify ?? new()).Distinct().Take(20).ToList();
        doc.ActionId = string.IsNullOrWhiteSpace(input.ActionId) ? null : input.ActionId;
        doc.ActionValues = doc.ActionId == null ? null : input.ActionValues;
        doc.UpdatedAt = DateTime.UtcNow;

        // validate against the ontology and the table's real columns now, not at 3 a.m.
        if (!OntologyGraphExplorerService.AutomationMeasures.Contains(doc.Measure)) throw new AutomationException(400, $"Unknown measure \"{doc.Measure}\".");
        if (doc.Measure != "count" && doc.Column == null) throw new AutomationException(400, "Choose the column to measure.");
        if (!Ops.Contains(doc.Op)) throw new AutomationException(400, $"Comparison \"{doc.Op}\" isn't supported.");
        var target = await TargetAsync(productId, doc.EntityId);
        doc.EntityName = target.Entity.Name;
        Resolve(doc.Filters, target, DateTime.UtcNow);
        if (doc.Column != null && !target.Columns.Any(c => string.Equals(c.Name, doc.Column, StringComparison.OrdinalIgnoreCase)))
            throw new AutomationException(400, $"{target.Entity.Name} has no column {doc.Column}.");
        if (doc.ActionId != null)
        {
            var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString());
            var action = ontology?.Content?.Actions?.FirstOrDefault(a => a.Id == doc.ActionId)
                         ?? throw new AutomationException(400, "The chosen action isn't on this ontology.");
            if (action.EntityId != doc.EntityId) throw new AutomationException(400, $"\"{action.Name}\" changes another entity; choose an action on {target.Entity.Name}.");
            var allowed = action.Fields.Select(f => f.Column).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if ((doc.ActionValues ?? new()).Keys.Any(k => !allowed.Contains(k))) throw new AutomationException(400, "The proposed values change a column the action doesn't allow.");
            foreach (var f in action.Fields.Where(f => f.Required))
                if (!(doc.ActionValues ?? new()).TryGetValue(f.Column, out var v) || string.IsNullOrWhiteSpace(v))
                    throw new AutomationException(400, $"Set {f.Label ?? f.Column} for the proposed action.");
        }
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        return doc;
    }

    public async Task DeleteAsync(long productId, string key, CancellationToken ct)
    {
        await RequireOwnerAsync(productId, ct);
        var doc = await LoadAsync(productId, key);
        await _arango.QueryAsync<object>("REMOVE @k IN @@c", new Dictionary<string, object> { { "@c", Collection }, { "k", doc.Key } });
    }

    /// <summary>Evaluates now, as the signed-in user (owners only), and fires like a scheduled run would.</summary>
    public async Task<OntologyAutomationRunDoc> RunNowAsync(long productId, string key, CancellationToken ct)
    {
        await RequireOwnerAsync(productId, ct);
        var doc = await LoadAsync(productId, key);
        return await ExecuteAsync(doc, "manual", ct);
    }

    /// <summary>Evaluates a draft without saving or firing: the number it would read now and the rows behind it.</summary>
    public async Task<object> PreviewAsync(long productId, OntologyAutomationInput body, CancellationToken ct)
    {
        var input = body.ToDoc();
        await RequireOwnerAsync(productId, ct);
        var target = await TargetAsync(productId, input.EntityId);
        input.EntityName = target.Entity.Name;
        var filters = Resolve(input.Filters ?? new(), target, DateTime.UtcNow);
        var measure = (input.Measure ?? "count").ToLowerInvariant();
        try
        {
            var ev = await _data.EvaluateAutomationAsync(target, filters, measure, input.Column ?? "", SampleColumns(target, filters, input.Column), SampleSize);
            return new { value = ev.Value, rows = ev.Rows, met = Compare(ev.Value, input.Op ?? ">", input.Threshold), sql = ev.Sql, sample = ev.Sample, condition = Describe(input, filters) };
        }
        catch (InvalidOperationException ex) { throw new AutomationException(400, ex.Message); }
    }

    // ---------------------------------------------------------------- schedule

    /// <summary>Hangfire, every 5 minutes: runs the automations that are due, each as the person who set it up.</summary>
    public async Task RunDueAsync()
    {
        await EnsureAsync();
        var now = DateTime.UtcNow;
        var all = await _arango.QueryAsync<OntologyAutomationDoc>("FOR a IN @@c FILTER a.enabled == true RETURN a",
            new Dictionary<string, object> { { "@c", Collection } });
        var due = all.Where(a => a.LastRunAt == null || a.LastRunAt.Value.AddMinutes(a.EveryMinutes) <= now.AddSeconds(30)).ToList();
        foreach (var a in due)
        {
            try
            {
                var user = await _db.Users.AsNoTracking().Where(u => u.Id == a.CreatedById && u.CompanyId == a.CompanyId)
                    .Select(u => new { u.Id, u.CompanyId, u.RoleId }).FirstOrDefaultAsync();
                if (user == null)
                {
                    a.Enabled = false; a.State = "error"; a.LastError = "The person who set this up no longer has an account; it was paused.";
                    await _arango.UpsertVertexAsync(Collection, a.Key, a);
                    continue;
                }
                using var scope = _scopes.CreateScope();
                // the services read the user from the HTTP context: run as the automation's creator
                var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
                    new Claim("company_id", user.CompanyId.ToString(CultureInfo.InvariantCulture)),
                    new Claim("role_id", user.RoleId.ToString(CultureInfo.InvariantCulture)),
                }, "automation"));
                scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
                    new DefaultHttpContext { User = principal, RequestServices = scope.ServiceProvider };
                var svc = scope.ServiceProvider.GetRequiredService<OntologyAutomationService>();
                // still allowed to? (ownership may have moved)
                if (!await svc.IsOwnerAsync(long.Parse(a.ProductId, CultureInfo.InvariantCulture), default))
                {
                    a.Enabled = false; a.State = "error"; a.LastError = $"{a.CreatedBy ?? "Its creator"} is no longer an owner of the product; it was paused.";
                    await _arango.UpsertVertexAsync(Collection, a.Key, a);
                    continue;
                }
                await svc.ExecuteAsync(a, "schedule", default);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Ontology automation {Key} failed to run", a.Key);
            }
        }
    }

    // ---------------------------------------------------------------- run

    private async Task<OntologyAutomationRunDoc> ExecuteAsync(OntologyAutomationDoc a, string trigger, CancellationToken ct)
    {
        await EnsureAsync();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var now = DateTime.UtcNow;
        var run = new OntologyAutomationRunDoc
        {
            Key = Guid.NewGuid().ToString("N")[..16], AutomationId = a.Key, ProductId = a.ProductId, CompanyId = a.CompanyId, At = now, Trigger = trigger,
        };
        var wasFiring = a.State == "firing";
        try
        {
            var productId = long.Parse(a.ProductId, CultureInfo.InvariantCulture);
            var target = await TargetAsync(productId, a.EntityId);
            var filters = Resolve(a.Filters, target, now);
            run.Condition = Describe(a, filters);
            var ev = await _data.EvaluateAutomationAsync(target, filters, a.Measure, a.Column ?? "", SampleColumns(target, filters, a.Column), Math.Max(SampleSize, a.ActionId != null ? MaxProposals : 0));
            run.Value = ev.Value; run.Rows = ev.Rows; run.Sql = ev.Sql;
            run.Met = Compare(ev.Value, a.Op, a.Threshold);
            // the alert (and the run history other readers see) never carries values only owners may see
            run.Sample = ev.Sample.Take(SampleSize).Select(r => r.ToDictionary(kv => kv.Key, kv => ev.Hidden.Contains(kv.Key) ? OntologyGraphExplorerService.Masked : Plain(kv.Value), StringComparer.OrdinalIgnoreCase)).ToList();
            run.Fired = run.Met && (a.Mode == "always" || !wasFiring || trigger == "manual");
            a.State = run.Met ? "firing" : "ok";
            a.LastError = null;
            if (run.Fired)
            {
                a.LastFiredAt = now;
                if (a.ActionId != null)
                    run.Proposed = await ProposeAsync(productId, a, target, ev.Sample, ct);
                run.Notified = await NotifyAsync(productId, a, run, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            run.Error = ex is AutomationException or InvalidOperationException or DecisionIqException ? ex.Message : "The check could not run: " + ex.Message;
            if (run.Error.Length > 400) run.Error = run.Error[..400];
            a.State = "error"; a.LastError = run.Error;
            _log.LogWarning(ex, "Ontology automation {Name} ({Key}) failed", a.Name, a.Key);
        }
        run.DurationMs = sw.ElapsedMilliseconds;
        a.LastRunAt = now; a.LastValue = run.Value ?? a.LastValue;
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
        await _arango.UpsertVertexAsync(Collection, a.Key, a);
        return run;
    }

    /// <summary>Proposes the automation's action on each matching row through the action's normal approval.</summary>
    private async Task<List<string>> ProposeAsync(long productId, OntologyAutomationDoc a, OntologyGraphExplorerService.AutomationTarget target,
        List<Dictionary<string, object>> rows, CancellationToken ct)
    {
        var done = new List<string>();
        // same scope, same user (the signed-in owner, or the creator for a scheduled run)
        var actionSvc = _services.GetRequiredService<OntologyActionService>();
        foreach (var row in rows.Take(MaxProposals))
        {
            try
            {
                var req = new ActionRunRequest
                {
                    Row = row.ToDictionary(kv => kv.Key, kv => System.Text.Json.JsonSerializer.SerializeToElement(Plain(kv.Value))),
                    Values = new Dictionary<string, string?>(a.ActionValues ?? new(), StringComparer.OrdinalIgnoreCase),
                    Reason = $"Proposed by the automation \"{a.Name}\": the {Describe(a, Resolve(a.Filters, target, DateTime.UtcNow))} was {a.Op} {Fmt(a.Threshold)}.",
                };
                var r = await actionSvc.RequestAsync(productId, a.ActionId!, req, ct, automation: a.Name);
                done.Add(r.KeyValue);
            }
            catch (ActionException ex) when (ex.Status is 400 or 404 or 409)
            {
                // the row already has the values, or a request for it is already waiting: nothing to propose
            }
        }
        return done;
    }

    private async Task<List<string>> NotifyAsync(long productId, OntologyAutomationDoc a, OntologyAutomationRunDoc run, CancellationToken ct)
    {
        var to = a.Notify.Count > 0 ? a.Notify : new List<long> { a.CreatedById };
        var product = await _db.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => p.Name).FirstOrDefaultAsync(ct) ?? "the product";
        var sent = new List<string>();
        var subject = $"Alert: {a.Name} · {Fmt(run.Value ?? 0)} ({a.Op} {Fmt(a.Threshold)})";
        var html = Card(a, run, product, productId);
        foreach (var id in to)
        {
            try
            {
                var from = await BoxAsync(a.CreatedById, ct);
                var addr = await BoxAsync(id, ct);
                if (from == null || addr == null) continue;
                await _mail.SendAsync(a.CompanyId, a.CreatedById, new CollabSendInput { Automated = true,To = new() { addr }, Subject = subject, Html = html }, ct);
                sent.Add(await NameAsync(id, ct) ?? addr);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning("Ontology automation {Name}: email to {User} not sent: {Message}", a.Name, id, ex.Message);
            }
        }
        return sent;

        async Task<string?> BoxAsync(long id, CancellationToken c)
        {
            var addr = await _mail.AddressAsync(a.CompanyId, id, c);
            if (addr != null) return addr;
            await _mail.MailboxAsync(a.CompanyId, id, true, null, c);
            return await _mail.AddressAsync(a.CompanyId, id, c);
        }
    }

    // ---------------------------------------------------------------- helpers

    private async Task<OntologyGraphExplorerService.AutomationTarget> TargetAsync(long productId, string entityId)
    {
        if (string.IsNullOrWhiteSpace(entityId)) throw new AutomationException(400, "Choose the entity to watch.");
        try { return await _data.AutomationTargetAsync(productId.ToString(), entityId); }
        catch (InvalidOperationException ex) { throw new AutomationException(400, ex.Message); }
    }

    /// <summary>Relative dates resolved (today, today-1…) and the filters checked against the table's columns.</summary>
    internal static List<(RowFilter F, Models.Graph.ColumnVertex Col)> Resolve(List<RowFilter> filters, OntologyGraphExplorerService.AutomationTarget t, DateTime nowUtc)
    {
        // a computed property is a condition too: "computed:At risk" = true (checked against the entity's saved definitions)
        var asComputed = filters.Where(f => (f.Column ?? "").StartsWith(OntologyGraphExplorerService.ComputedPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
        var computedFilters = new List<(RowFilter F, Models.Graph.ColumnVertex Col)>();
        foreach (var f in asComputed)
        {
            var name = f.Column[OntologyGraphExplorerService.ComputedPrefix.Length..].Trim();
            var def = (t.Entity.Computed ?? new()).FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))
                      ?? throw new AutomationException(400, $"\"{name}\" isn't a computed property of {t.Entity.Name}.");
            var want = (f.Values?.FirstOrDefault() ?? "true").Trim().ToLowerInvariant();
            if (f.Op != "=" || want is not ("true" or "false")) throw new AutomationException(400, $"The condition on \"{def.Name}\" must be \"is true\" or \"is false\".");
            computedFilters.Add((new RowFilter { Column = OntologyGraphExplorerService.ComputedPrefix + def.Name, Op = "=", Values = new() { want } },
                new Models.Graph.ColumnVertex { Name = OntologyGraphExplorerService.ComputedPrefix + def.Name, DataType = "boolean" }));
        }
        var resolved = filters.Except(asComputed).Select(f => new RowFilter
        {
            Column = f.Column, Op = f.Op,
            Values = (f.Values ?? new()).Select(v => ResolveRelative(v, nowUtc)).ToList(),
        });
        try { return RowFilters.Validate(resolved, t.Columns, t.Entity.Name).Concat(computedFilters).ToList(); }
        catch (DecisionIqException ex) { throw new AutomationException(ex.Status, ex.Message); }
    }

    public static string ResolveRelative(string v, DateTime nowUtc)
    {
        var m = Relative.Match(v ?? "");
        if (!m.Success) return v ?? "";
        var days = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        if (m.Groups[1].Value == "-") days = -days;
        return nowUtc.Date.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public static bool Compare(double v, string op, double t) => op switch
    {
        ">" => v > t,
        ">=" => v >= t,
        "<" => v < t,
        "<=" => v <= t,
        "=" => Math.Abs(v - t) < 1e-9,
        "!=" => Math.Abs(v - t) >= 1e-9,
        _ => false,
    };

    /// <summary>Columns shown for the rows behind the number: the key-like ones, the filtered ones and the measured one.</summary>
    private static List<string> SampleColumns(OntologyGraphExplorerService.AutomationTarget t, List<(RowFilter F, Models.Graph.ColumnVertex Col)> filters, string? column)
    {
        var cols = new List<string>();
        var key = t.Columns.FirstOrDefault(c => c.IsPrimaryKey)?.Name;
        if (key != null) cols.Add(key);
        var grounded = (t.Entity.KeyAttributes ?? new()).Select(a => a.Column).Where(c => c != null).Cast<string>();
        cols.AddRange(grounded.Take(6));
        cols.AddRange(filters.Select(f => f.Col.Name));
        if (!string.IsNullOrWhiteSpace(column)) cols.Add(column);
        // every column of the table too, so a proposed action can find its key column (the email shows a few)
        cols.AddRange(t.Columns.Select(c => c.Name).Take(40));
        var known = t.Columns.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return cols.Where(known.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Describe(OntologyAutomationDoc a, List<(RowFilter F, Models.Graph.ColumnVertex Col)> filters)
    {
        var what = a.Measure switch
        {
            "count" => $"count of {a.EntityName ?? "rows"}",
            "count_distinct" => $"distinct {a.Column}",
            _ => $"{a.Measure} of {a.Column}",
        };
        return filters.Count == 0 ? what : $"{what} where {RowFilters.Describe(filters).Replace(" · ", " and ")}";
    }

    private static object? Plain(object? v) => v switch
    {
        null or DBNull => null,
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset o => o.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        string or bool => v,
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    public static string Fmt(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? Math.Round(v).ToString("N0", CultureInfo.InvariantCulture) : v.ToString("N2", CultureInfo.InvariantCulture);

    public async Task<bool> IsOwnerAsync(long productId, CancellationToken ct)
    {
        var p = await _db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId && x.CompanyId == _user.CompanyId, ct);
        if (p == null) return false;
        var me = _user.UserId.ToString(CultureInfo.InvariantCulture);
        return p.OwnerId == _user.UserId
               || (p.Custodians?.Any(u => string.Equals(u.Id?.ToString(), me, StringComparison.Ordinal)) ?? false)
               || (p.Approvals?.Any(x => string.Equals(x.Signatory, me, StringComparison.Ordinal)) ?? false);
    }

    private async Task RequireOwnerAsync(long productId, CancellationToken ct)
    {
        if (!await IsOwnerAsync(productId, ct))
            throw new AutomationException(403, "Only the product's owner, custodians or approvers can set up automations on its data.");
    }

    private async Task<OntologyAutomationDoc> LoadAsync(long productId, string key)
    {
        await EnsureAsync();
        var list = await _arango.QueryAsync<OntologyAutomationDoc>("FOR a IN @@c FILTER a._key == @k AND a.productId == @p AND a.companyId == @co RETURN a",
            new Dictionary<string, object> { { "@c", Collection }, { "k", key }, { "p", productId.ToString() }, { "co", _user.CompanyId } });
        return list.FirstOrDefault() ?? throw new AutomationException(404, "Automation not found.");
    }

    private Task<string?> NameAsync(long id, CancellationToken ct) =>
        _db.Users.Where(u => u.Id == id).Select(u => u.Name).FirstOrDefaultAsync(ct);

    private async Task EnsureAsync()
    {
        if (_ready) return;
        foreach (var c in new[] { Collection, RunCollection })
        {
            try { await _arango.CreateCollectionAsync(c); }
            catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
        }
        _ready = true;
    }

    private string AppUrl => (_cfg["Collab:AppUrl"] ?? "https://localhost:7771").TrimEnd('/');
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    private string Card(OntologyAutomationDoc a, OntologyAutomationRunDoc run, string product, long productId)
    {
        var cols = run.Sample.FirstOrDefault()?.Keys.Take(6).ToList() ?? new();
        var table = run.Sample.Count == 0 ? "" :
            "<table style=\"border-collapse:collapse;font-size:13px;width:100%;margin:0 0 16px\"><tr>"
            + string.Concat(cols.Select(c => $"<th style=\"text-align:left;border-bottom:1px solid #dadce0;padding:4px 6px\">{E(c)}</th>")) + "</tr>"
            + string.Concat(run.Sample.Take(SampleSize).Select(r => "<tr>" + string.Concat(cols.Select(c => $"<td style=\"border-bottom:1px solid #f1f3f4;padding:4px 6px\">{E(r.TryGetValue(c, out var v) ? v?.ToString() : "")}</td>")) + "</tr>"))
            + "</table>";
        var proposed = run.Proposed.Count == 0 ? "" :
            $"<p style=\"font-size:14px;margin:0 0 12px\">Proposed for approval on {run.Proposed.Count} row{(run.Proposed.Count == 1 ? "" : "s")}: {E(string.Join(", ", run.Proposed.Take(10)))}{(run.Proposed.Count > 10 ? "…" : "")}.</p>";
        return "<div style=\"font-family:Arial,Helvetica,sans-serif;color:#202124;max-width:620px;margin:0 auto;border:1px solid #dadce0;border-radius:8px;padding:28px 32px\">"
               + $"<h2 style=\"font-weight:400;font-size:22px;margin:0 0 8px\">{E(a.Name)}</h2>"
               + $"<p style=\"font-size:14px;line-height:20px;margin:0 0 12px\">On {E(product)}, the {E(run.Condition)} is <b>{E(Fmt(run.Value ?? 0))}</b> ({E(a.Op)} {E(Fmt(a.Threshold))}), from {E(Fmt(run.Rows ?? 0))} rows.</p>"
               + proposed + table
               + $"<a href=\"{E($"{AppUrl}/products?automations={productId}")}\" style=\"display:inline-block;background:#1a73e8;color:#fff;text-decoration:none;padding:9px 24px;border-radius:4px;font-size:14px;font-weight:500\">Open automations</a>"
               + $"<p style=\"color:#5f6368;font-size:12px;margin:22px 0 0\">Checked every {E(Every(a.EveryMinutes))} by ValuePulse automations; set up by {E(a.CreatedBy)}.</p></div>";
    }

    private static string Every(int m) => m < 60 ? $"{m} minutes" : m == 60 ? "hour" : m < 1440 ? $"{m / 60} hours" : "day";
}
