using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Access management → Audit log: every recorded access and change in the company — who (person, integration or
/// system), through which channel (ui, api, chat, mcp, job, promotion), what, on which resource, allowed or denied,
/// rows for queries — with filters and CSV export. For people who administer roles or the company.
/// </summary>
[ApiController]
[Route("audit/log")]
public sealed class AuditLogController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _me;
    private readonly ArangoGraphService _arango;
    private readonly IConfiguration _cfg;

    public AuditLogController(AppDbContext db, ICurrentUserContext me, ArangoGraphService arango, IConfiguration cfg)
    {
        _db = db;
        _me = me;
        _arango = arango;
        _cfg = cfg;
    }

    private bool CanRead => JwtScopeClaims.HasScope(User, "roles", "roleUpdate") || JwtScopeClaims.HasScope(User, "company", "companyUpdate");
    private IActionResult Denied() => StatusCode(403, new { message = "Only people who administer roles or the company can read the audit log." });

    public sealed record Filter(DateTime? From, DateTime? To, long? UserId, string? Channel, string? Action, string? Kind, string? Outcome, string? Q, int Skip = 0, int Limit = 50, bool Support = false);

    private IQueryable<AccessEventDb> Query(Filter f)
    {
        var q = _db.AccessEvents.AsNoTracking().Where(e => e.CompanyId == _me.CompanyId);
        if (f.From != null) q = q.Where(e => e.AtUtc >= f.From.Value.ToUniversalTime());
        if (f.To != null) q = q.Where(e => e.AtUtc < f.To.Value.ToUniversalTime());
        if (f.UserId != null) q = q.Where(e => e.UserId == f.UserId);
        // "ValuePulse support" in the person filter: every support account of the company (one per provider person)
        if (f.Support)
        {
            var support = _db.Users.Where(u => u.CompanyId == _me.CompanyId && u.Kind == "support").Select(u => (long?)u.Id);
            q = q.Where(e => support.Contains(e.UserId));
        }
        if (!string.IsNullOrWhiteSpace(f.Channel)) q = q.Where(e => e.Channel == f.Channel);
        if (!string.IsNullOrWhiteSpace(f.Action)) q = q.Where(e => e.Action.StartsWith(f.Action));
        if (!string.IsNullOrWhiteSpace(f.Kind)) { var kind = f.Kind.ToLowerInvariant(); q = q.Where(e => e.ResourceKind.ToLower() == kind); }
        if (f.Outcome == "denied") q = q.Where(e => !e.Allowed);
        else if (f.Outcome == "allowed") q = q.Where(e => e.Allowed);
        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var like = $"%{f.Q.Trim()}%";
            q = q.Where(e => EF.Functions.ILike(e.Action, like) || EF.Functions.ILike(e.ResourceId, like) || (e.Detail != null && EF.Functions.ILike(e.Detail, like)) || (e.Ip != null && EF.Functions.ILike(e.Ip, like)));
        }
        return q;
    }

    /// <summary>Names for the people and resources of a page of events (ids stay in the record).</summary>
    private async Task<(Dictionary<long, (string Name, string Email, string Kind)> People, Dictionary<(string, string), string> Names)> NamesAsync(List<AccessEventDb> events, CancellationToken ct)
    {
        var userIds = events.Where(e => e.UserId != null).Select(e => e.UserId!.Value).Distinct().ToList();
        var people = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id) && u.CompanyId == _me.CompanyId)
            .ToDictionaryAsync(u => u.Id, u => (u.Kind == "support" ? SupportAccessService.PublicName : u.Name, u.Email, u.Kind), ct);
        var names = new Dictionary<(string, string), string>();
        long[] Ids(string kind) => events.Where(e => e.ResourceKind == kind && long.TryParse(e.ResourceId, out _)).Select(e => long.Parse(e.ResourceId)).Distinct().ToArray();
        var productIds = Ids(ResourceGrantKinds.Product);
        var connectionIds = Ids(ResourceGrantKinds.Connection);
        foreach (var p in await _db.Products.AsNoTracking().Where(x => productIds.Contains(x.Id) && x.CompanyId == _me.CompanyId).Select(x => new { x.Id, x.Name }).ToListAsync(ct))
            names[(ResourceGrantKinds.Product, p.Id.ToString())] = p.Name;
        foreach (var c in await _db.Connections.AsNoTracking().Where(x => connectionIds.Contains(x.Id) && x.CompanyId == _me.CompanyId).Select(x => new { x.Id, x.Name }).ToListAsync(ct))
            names[(ResourceGrantKinds.Connection, c.Id.ToString())] = c.Name;
        // Access management changes are recorded as kind "access": a numeric id is a person, anything else a team
        foreach (var kind in new[] { "user", "serviceprincipal", ResourceGrantKinds.UserDelegate, "access" })
        {
            var ids = Ids(kind);
            foreach (var u in await _db.Users.AsNoTracking().Where(x => ids.Contains(x.Id) && x.CompanyId == _me.CompanyId).Select(x => new { x.Id, x.Name }).ToListAsync(ct))
                names[(kind, u.Id.ToString())] = u.Name;
        }
        foreach (var kind in new[] { "role", ResourceGrantKinds.RoleDelegate })
        {
            var ids = Ids(kind);
            foreach (var r in await _db.Roles.AsNoTracking().Where(x => ids.Contains(x.Id) && x.CompanyId == _me.CompanyId).Select(x => new { x.Id, x.Name }).ToListAsync(ct))
                names[(kind, r.Id.ToString())] = r.Name;
        }
        try
        {
            var teamKeys = events.Where(e => e.ResourceKind == "access" && !long.TryParse(e.ResourceId, out _)).Select(e => e.ResourceId).ToHashSet();
            if (teamKeys.Count > 0)
                foreach (var t in await HttpContext.RequestServices.GetRequiredService<AccessTeamService>().ListAsync(_me.CompanyId))
                    if (teamKeys.Contains(t.Key)) names[("access", t.Key)] = t.Name;
            if (events.Any(e => e.ResourceKind == "dataaccess"))
                foreach (var d in await HttpContext.RequestServices.GetRequiredService<DataAccessRequests>().DepartmentsAsync(ct))
                    names[("dataaccess", d.Id)] = d.Name;
        }
        catch (Exception) { /* names are a convenience */ }
        // what's gone (deleted roles, teams, domains) or was recorded without an id: the name the change recorded,
        // on this event or an earlier one for the same resource
        // governance settings changes made before they were named (recorded as "-")
        foreach (var e in events.Where(e => e.ResourceKind == "Governance"))
            names.TryAdd((e.ResourceKind, e.ResourceId), "Governance settings");
        var unnamed = events.Where(e => !names.ContainsKey((e.ResourceKind, e.ResourceId))).ToList();
        foreach (var e in unnamed)
            if (RecordedName(e.Detail) is { } own) names[(e.ResourceKind, e.ResourceId)] = own;
        var missingIds = unnamed.Where(e => e.ResourceId != "-" && !names.ContainsKey((e.ResourceKind, e.ResourceId))).Select(e => e.ResourceId).Distinct().ToList();
        if (missingIds.Count > 0)
        {
            var marker = $"\"{AuditChangesFilter.NameKey}\":";
            foreach (var h in await _db.AccessEvents.AsNoTracking()
                         .Where(x => x.CompanyId == _me.CompanyId && missingIds.Contains(x.ResourceId) && x.Detail != null && x.Detail.Contains(marker))
                         .OrderByDescending(x => x.AtUtc).Take(500).Select(x => new { x.ResourceKind, x.ResourceId, x.Detail }).ToListAsync(ct))
                if (!names.ContainsKey((h.ResourceKind, h.ResourceId)) && RecordedName(h.Detail) is { } n) names[(h.ResourceKind, h.ResourceId)] = n;
        }
        var boardKeys = events.Where(e => e.ResourceKind == ResourceGrantKinds.BiBoard).Select(e => e.ResourceId).Distinct().ToList();
        var tableKeys = events.Where(e => e.ResourceKind == ResourceGrantKinds.Repository).Select(e => e.ResourceId).Distinct().ToList();
        try
        {
            if (boardKeys.Count > 0)
                foreach (var b in await _arango.QueryAsync<KeyName>("FOR b IN Board FILTER b._key IN @k AND b.companyId == @co RETURN { Key: b._key, Name: b.name }",
                             new Dictionary<string, object> { ["k"] = boardKeys, ["co"] = _me.CompanyId }))
                    names[(ResourceGrantKinds.BiBoard, b.Key)] = b.Name ?? b.Key;
            if (tableKeys.Count > 0)
                foreach (var t in await _arango.QueryAsync<KeyName>("FOR t IN Table FILTER t._key IN @k RETURN { Key: t._key, Name: t.fullName || t.name }",
                             new Dictionary<string, object> { ["k"] = tableKeys }))
                    names[(ResourceGrantKinds.Repository, t.Key)] = t.Name ?? t.Key;
        }
        catch (Exception) { /* names are a convenience */ }
        return (people, names);
    }

    private static readonly System.Text.RegularExpressions.Regex NameInDetail = new("^\\{\"" + AuditChangesFilter.NameKey + "\":\"((?:[^\"\\\\]|\\\\.)*)\"");

    /// <summary>The resource name a change recorded at the start of its detail JSON (see <see cref="AuditChangesFilter"/>).</summary>
    private static string? RecordedName(string? detail)
    {
        if (string.IsNullOrEmpty(detail)) return null;
        var m = NameInDetail.Match(detail);
        if (!m.Success) return null;
        try { return System.Text.Json.JsonSerializer.Deserialize<string>("\"" + m.Groups[1].Value + "\""); } catch { return m.Groups[1].Value; }
    }

    /// <summary>Support visits name the provider's staff member: only the back office sees that, the company sees "ValuePulse support".</summary>
    private async Task<bool> BackofficeAsync() =>
        (await HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.Authorization.IAuthorizationService>().AuthorizeAsync(User, null, "BackofficeAdmin")).Succeeded;

    private sealed class KeyName { public string Key { get; set; } = ""; public string? Name { get; set; } }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] Filter f, CancellationToken ct)
    {
        if (!CanRead) return Denied();
        var q = Query(f);
        var total = await q.CountAsync(ct);
        var page = await q.OrderByDescending(e => e.AtUtc).ThenByDescending(e => e.Id).Skip(Math.Max(0, f.Skip)).Take(Math.Clamp(f.Limit, 1, 200)).ToListAsync(ct);
        var (people, names) = await NamesAsync(page, ct);
        var backoffice = await BackofficeAsync();
        return Ok(new
        {
            total,
            retentionDays = _cfg.GetValue("Audit:RetentionDays", 365),
            events = page.Select(e => new
            {
                id = e.Id,
                at = DateTime.SpecifyKind(e.AtUtc, DateTimeKind.Utc),
                user = e.UserId != null && people.TryGetValue(e.UserId.Value, out var p) ? new { id = e.UserId.ToString(), name = p.Name, email = p.Email } : null,
                actorType = e.ActorType ?? (e.UserId == null ? "system" : "user"),
                channel = e.Channel,
                action = e.Action,
                kind = e.ResourceKind,
                resourceId = e.ResourceId,
                resourceName = names.TryGetValue((e.ResourceKind, e.ResourceId), out var n) ? n : null,
                allowed = e.Allowed,
                via = e.Via,
                detail = backoffice ? e.Detail : SupportAccessService.CustomerVisitDetail(e.Action, e.Detail),
                rows = e.Rows,
                ip = e.Ip,
                requestId = e.RequestId,
            }),
        });
    }

    /// <summary>The values to filter by (last 90 days).</summary>
    [HttpGet("facets")]
    public async Task<IActionResult> Facets(CancellationToken ct)
    {
        if (!CanRead) return Denied();
        var since = DateTime.UtcNow.AddDays(-90);
        var q = _db.AccessEvents.AsNoTracking().Where(e => e.CompanyId == _me.CompanyId && e.AtUtc >= since);
        var actions = await q.Select(e => e.Action).Distinct().OrderBy(a => a).Take(300).ToListAsync(ct);
        var people = await _db.Users.AsNoTracking().Where(u => u.CompanyId == _me.CompanyId && u.Status != "deleted" && u.Kind != "support")
            .OrderBy(u => u.Name).Select(u => new { id = u.Id.ToString(), name = u.Name, kind = u.Kind }).ToListAsync(ct);
        if (await _db.Users.AsNoTracking().AnyAsync(u => u.CompanyId == _me.CompanyId && u.Kind == "support", ct))
            people.Add(new { id = "support", name = (string)SupportAccessService.PublicName, kind = "support" });
        return Ok(new
        {
            channels = await q.Where(e => e.Channel != null).Select(e => e.Channel!).Distinct().OrderBy(c => c).ToListAsync(ct),
            kinds = await q.Select(e => e.ResourceKind).Distinct().OrderBy(k => k).ToListAsync(ct),
            actions,
            // the provider's support account isn't one of the company's people (its actions still show, as "ValuePulse support")
            // so they appear once, generically, as "ValuePulse support" (id "support" filters on all support accounts)
            people,
        });
    }

    /// <summary>The filtered events as CSV (up to 50,000 rows).</summary>
    [HttpGet("csv")]
    public async Task<IActionResult> Csv([FromQuery] Filter f, CancellationToken ct)
    {
        if (!CanRead) return Denied();
        var rows = await Query(f).OrderByDescending(e => e.AtUtc).Take(50_000).ToListAsync(ct);
        var (people, names) = await NamesAsync(rows, ct);
        var backoffice = await BackofficeAsync();
        static string C(string? s) => s == null ? "" : "\"" + s.Replace("\"", "\"\"") + "\"";
        var sb = new StringBuilder("time_utc,person,email,actor,channel,action,kind,resource_id,resource,outcome,via,rows,ip,request_id,detail\n");
        foreach (var e in rows)
        {
            people.TryGetValue(e.UserId ?? 0, out var p);
            names.TryGetValue((e.ResourceKind, e.ResourceId), out var n);
            sb.Append(string.Join(",", e.AtUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"), C(p.Name), C(p.Email), C(e.ActorType), C(e.Channel), C(e.Action), C(e.ResourceKind),
                C(e.ResourceId), C(n), e.Allowed ? "allowed" : "denied", C(e.Via), e.Rows?.ToString() ?? "", C(e.Ip), C(e.RequestId), C(backoffice ? e.Detail : SupportAccessService.CustomerVisitDetail(e.Action, e.Detail)))).Append('\n');
        }
        await HttpContext.RequestServices.GetRequiredService<AccessEventLog>().WriteAsync(_me.CompanyId, "Audit", "export", _me.UserId, "audit.export", true, "csv",
            detail: $"{rows.Count} events", collapse: false, ct: ct);
        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"audit-log-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }
}
