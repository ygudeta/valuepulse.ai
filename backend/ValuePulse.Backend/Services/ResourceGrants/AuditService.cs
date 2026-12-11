using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Repository.Repository;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

public sealed class AuditEventDto
{
    [JsonPropertyName("at")] public DateTime At { get; set; }
    [JsonPropertyName("user")] public AccessPersonDto? User { get; set; }
    [JsonPropertyName("action")] public string Action { get; set; } = "";
    [JsonPropertyName("allowed")] public bool Allowed { get; set; }
    [JsonPropertyName("via")] public string? Via { get; set; }
    [JsonPropertyName("grantName")] public string? GrantName { get; set; }
    [JsonPropertyName("detail")] public string? Detail { get; set; }
    [JsonPropertyName("ip")] public string? Ip { get; set; }
    [JsonPropertyName("client")] public string? Client { get; set; }
}

public sealed class AuditSummaryDto
{
    [JsonPropertyName("events")] public int Events { get; set; }
    [JsonPropertyName("people")] public int People { get; set; }
    [JsonPropertyName("denied")] public int Denied { get; set; }
    [JsonPropertyName("changes")] public int Changes { get; set; }
}

public sealed class AuditTrailDto
{
    [JsonPropertyName("days")] public int Days { get; set; }
    [JsonPropertyName("summary")] public AuditSummaryDto Summary { get; set; } = new();
    [JsonPropertyName("events")] public List<AuditEventDto> Events { get; set; } = new();
}

/// <summary>One row of Databricks system.access.audit (see docs: admin/system-tables/audit-logs).</summary>
public sealed class SourceAuditEventDto
{
    [JsonPropertyName("at")] public string At { get; set; } = "";
    /// <summary>user_identity.email (an email for people, an application id for service principals).</summary>
    [JsonPropertyName("who")] public string? Who { get; set; }
    /// <summary>identity_metadata.run_by_display_name: who initiated it, by name.</summary>
    [JsonPropertyName("whoName")] public string? WhoName { get; set; }
    /// <summary>identity_metadata.run_as_display_name, when authorization used a different identity.</summary>
    [JsonPropertyName("runAs")] public string? RunAs { get; set; }
    /// <summary>identity_metadata.acting_resource_display_name: an app acting on someone's behalf.</summary>
    [JsonPropertyName("actingResource")] public string? ActingResource { get; set; }
    [JsonPropertyName("errorMessage")] public string? ErrorMessage { get; set; }
    [JsonPropertyName("requestId")] public string? RequestId { get; set; }
    [JsonPropertyName("sessionId")] public string? SessionId { get; set; }
    [JsonPropertyName("eventId")] public string? EventId { get; set; }
    [JsonPropertyName("workspaceId")] public string? WorkspaceId { get; set; }
    [JsonPropertyName("auditLevel")] public string? AuditLevel { get; set; }
    /// <summary>request_params as JSON (keys depend on the request; some are masked for non-admins).</summary>
    [JsonPropertyName("params")] public string? Params { get; set; }
    [JsonPropertyName("service")] public string? Service { get; set; }
    [JsonPropertyName("action")] public string? Action { get; set; }
    [JsonPropertyName("target")] public string? Target { get; set; }
    [JsonPropertyName("ip")] public string? Ip { get; set; }
    [JsonPropertyName("client")] public string? Client { get; set; }
    [JsonPropertyName("status")] public string? Status { get; set; }
}

public sealed class SourceAuditDto
{
    [JsonPropertyName("available")] public bool Available { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("connection")] public string? Connection { get; set; }
    /// <summary>Tables (or catalog) the events were filtered to.</summary>
    [JsonPropertyName("scope")] public List<string> Scope { get; set; } = new();
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    [JsonPropertyName("days")] public int Days { get; set; }
    [JsonPropertyName("events")] public List<SourceAuditEventDto> Events { get; set; } = new();
}

/// <summary>
/// The Audit tab: (1) who accessed a product/connection in ValuePulse and how access changed, from the access log;
/// (2) who touched the underlying tables in the source platform (Databricks system.access.audit).
/// </summary>
public sealed class AuditService
{
    private const int MaxEvents = 500;
    private const int MaxSourceEvents = 200;

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;
    private readonly ArangoGraphService _arango;
    private readonly DatabricksRepository _databricks;
    private readonly ILogger<AuditService> _logger;

    public AuditService(AppDbContext db, ICurrentUserContext current, ArangoGraphService arango, DatabricksRepository databricks, ILogger<AuditService> logger)
    {
        _db = db;
        _current = current;
        _arango = arango;
        _databricks = databricks;
        _logger = logger;
    }

    public async Task<AuditTrailDto> GetTrailAsync(string kind, string resourceId, int days, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 1, 365);
        var since = DateTime.UtcNow.AddDays(-days);
        var rows = await _db.AccessEvents.AsNoTracking()
            .Where(e => e.CompanyId == _current.CompanyId && e.ResourceKind == kind && e.ResourceId == resourceId && e.AtUtc >= since)
            .OrderByDescending(e => e.AtUtc).Take(MaxEvents)
            .ToListAsync(ct);
        var userIds = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Name, u.Email }).ToDictionaryAsync(u => u.Id, ct);
        var grantIds = rows.Where(r => r.GrantId != null).Select(r => r.GrantId!.Value).Distinct().ToList();
        var grantNames = await _db.ResourceGrants.AsNoTracking().Where(g => grantIds.Contains(g.Id))
            .Select(g => new { g.Id, g.Name }).ToDictionaryAsync(g => g.Id, g => g.Name, ct);

        var trail = new AuditTrailDto { Days = days };
        trail.Events = rows.Select(r => new AuditEventDto
        {
            At = DateTime.SpecifyKind(r.AtUtc, DateTimeKind.Utc),
            User = r.UserId is long id && users.TryGetValue(id, out var u)
                ? new AccessPersonDto { Id = u.Id.ToString(), Name = u.Name ?? u.Email ?? $"User {u.Id}", Email = u.Email }
                : r.UserId is long missing ? new AccessPersonDto { Id = missing.ToString(), Name = $"User {missing}" } : null,
            Action = r.Action,
            Allowed = r.Allowed,
            Via = r.Via,
            GrantName = r.GrantId is Guid gid && grantNames.TryGetValue(gid, out var gn) ? gn : null,
            Detail = r.Detail,
            Ip = r.Ip,
            Client = Client(r.UserAgent),
        }).ToList();
        trail.Summary = new AuditSummaryDto
        {
            Events = rows.Count,
            People = userIds.Count,
            Denied = rows.Count(r => !r.Allowed),
            Changes = rows.Count(r => r.Via == "change"),
        };
        return trail;
    }

    public async Task<SourceAuditDto> GetSourceAsync(string kind, string resourceId, int days, CancellationToken ct = default)
    {
        days = Math.Clamp(days, 1, 90);
        var dto = new SourceAuditDto { Days = days };
        if (!long.TryParse(resourceId, out var id)) return Unavailable(dto, "Unknown resource.");

        ConnectionDB? connection = null;
        var tables = new List<string>();
        string? catalog = null;

        if (kind == ResourceGrantKinds.Product)
        {
            var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == _current.CompanyId, ct);
            if (product == null) return Unavailable(dto, "Product not found.");
            var assets = product.Kit == "360" && product.Assets?.Count > 0
                ? await _db.Products.AsNoTracking().Where(p => product.Assets.Contains(p.Id) && p.CompanyId == _current.CompanyId).ToListAsync(ct)
                : new List<ProductDB> { product };
            foreach (var a in assets.Where(a => !string.IsNullOrEmpty(a.RepositoryId)))
            {
                try
                {
                    var t = await _arango.GetVertexByKeyAsync<TableVertex>("Table", a.RepositoryId!);
                    if (!string.IsNullOrEmpty(t?.FullName)) tables.Add(t.FullName);
                }
                catch { /* table metadata missing: skip */ }
            }
            var connectionId = product.ConnectionId ?? assets.Select(a => a.ConnectionId).FirstOrDefault(c => c != null);
            if (connectionId != null)
                connection = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == connectionId && c.CompanyId == _current.CompanyId, ct);
        }
        else if (kind == ResourceGrantKinds.Connection)
        {
            connection = await _db.Connections.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.CompanyId == _current.CompanyId, ct);
            catalog = connection?.Resource?.Catalog;
        }

        if (connection == null) return Unavailable(dto, "No data connection behind this resource.");
        dto.Platform = connection.PlatformName;
        dto.Connection = connection.Name;
        if (!string.Equals(connection.PlatformName, "databricks", StringComparison.OrdinalIgnoreCase))
            return Unavailable(dto, $"Source-side audit is available for Databricks connections; this one is {connection.PlatformName}.");

        tables = tables.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string filter;
        if (tables.Count > 0)
        {
            var list = string.Join(", ", tables.Select(Lit));
            filter = $"(request_params['full_name_arg'] IN ({list}) OR request_params['table_full_name'] IN ({list}))";
            dto.Scope = tables;
        }
        else if (!string.IsNullOrWhiteSpace(catalog))
        {
            filter = $"(request_params['full_name_arg'] LIKE {Lit(catalog + ".%")} OR request_params['catalog_name'] = {Lit(catalog)} OR request_params['name'] = {Lit(catalog)})";
            dto.Scope = new() { $"{catalog} (catalog)" };
        }
        else return Unavailable(dto, "No tables or catalog to look up in the source audit log.");

        // Columns per the system.access.audit schema; filter on event_date (partition) for performance.
        var sql = $@"SELECT event_time, coalesce(user_identity.email, '') AS who,
                    identity_metadata.run_by_display_name AS who_name,
                    identity_metadata.run_as_display_name AS run_as,
                    identity_metadata.acting_resource_display_name AS acting_resource,
                    service_name, action_name,
                    coalesce(request_params['full_name_arg'], request_params['table_full_name'], request_params['name'], '') AS target,
                    source_ip_address, user_agent, cast(response.status_code AS STRING) AS status, response.error_message AS error_message,
                    request_id, session_id, event_id, workspace_id, audit_level, to_json(request_params) AS params
                 FROM system.access.audit
                 WHERE event_date >= date_sub(current_date(), {days}) AND {filter}
                 ORDER BY event_time DESC";
        try
        {
            var result = await _databricks.ExecuteQuery(connection, new QueryRequestModel { Input = sql, Limit = MaxSourceEvents, Dialect = "databricks" }, ct);
            if (!string.IsNullOrEmpty(result?.ErrorMessage) || result?.Output?.Rows?.Data == null)
            {
                var msg = result?.ErrorMessage ?? "";
                _logger.LogWarning("Source audit query failed for {Kind}/{Id}: {Error}", LogSafe.Clean(kind), LogSafe.Clean(resourceId), msg);
                return Unavailable(dto, msg.Contains("PERMISSION", StringComparison.OrdinalIgnoreCase) || msg.Contains("denied", StringComparison.OrdinalIgnoreCase)
                    ? "This connection's credentials can't read Databricks audit logs (system.access.audit). Grant SELECT on it to see source access here."
                    : "Couldn't read the Databricks audit log right now.");
            }
            var cols = result.Output.Columns.Data.Select(c => c.Name).ToList();
            string? Get(List<object> row, string name) { var i = cols.IndexOf(name); return i >= 0 && i < row.Count ? row[i]?.ToString() : null; }
            dto.Events = result.Output.Rows.Data.Select(r => new SourceAuditEventDto
            {
                At = Get(r, "event_time") ?? "",
                Who = Get(r, "who") is { Length: > 0 } w ? w : null,
                Service = Get(r, "service_name"),
                Action = Get(r, "action_name"),
                Target = Get(r, "target") is { Length: > 0 } t ? t : null,
                Ip = Get(r, "source_ip_address") is { Length: > 0 } ip ? ip : null,
                Client = Client(Get(r, "user_agent")),
                Status = Get(r, "status"),
                WhoName = Get(r, "who_name") is { Length: > 0 } wn ? wn : null,
                RunAs = Get(r, "run_as") is { Length: > 0 } ra ? ra : null,
                ActingResource = Get(r, "acting_resource") is { Length: > 0 } ar ? ar : null,
                ErrorMessage = Get(r, "error_message") is { Length: > 0 } em ? em : null,
                RequestId = Get(r, "request_id"),
                SessionId = Get(r, "session_id"),
                EventId = Get(r, "event_id"),
                WorkspaceId = Get(r, "workspace_id"),
                AuditLevel = Get(r, "audit_level"),
                Params = Get(r, "params"),
            }).ToList();
            dto.Available = true;
            return dto;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Source audit query failed for {Kind}/{Id}", LogSafe.Clean(kind), LogSafe.Clean(resourceId));
            return Unavailable(dto, "Couldn't read the Databricks audit log right now.");
        }
    }

    private static SourceAuditDto Unavailable(SourceAuditDto dto, string reason)
    {
        dto.Available = false;
        dto.Reason = reason;
        return dto;
    }

    private static string Lit(string s) => "'" + s.Replace("'", "''") + "'";

    /// <summary>"Chrome on macOS", "Python SDK", "Databricks SQL"... from a raw user agent.</summary>
    public static string? Client(string? ua)
    {
        if (string.IsNullOrWhiteSpace(ua)) return null;
        string os = ua.Contains("Mac OS") ? "macOS" : ua.Contains("Windows") ? "Windows" : ua.Contains("Linux") ? "Linux" : ua.Contains("iPhone") ? "iOS" : "";
        string? browser = ua.Contains("Edg/") ? "Edge" : ua.Contains("Chrome/") ? "Chrome" : ua.Contains("Firefox/") ? "Firefox" : ua.Contains("Safari/") ? "Safari" : null;
        if (browser != null) return os.Length > 0 ? $"{browser} on {os}" : browser;
        var first = ua.Split(' ', '/')[0];
        return first.Length > 40 ? first[..40] : first;
    }
}
