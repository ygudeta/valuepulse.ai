using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.API.Workflow;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

public sealed class DataAccessException : Exception
{
    public int Status { get; }
    public DataAccessException(int status, string message) : base(message) { Status = status; }
}

public sealed class AccessRequesterDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("email")] public string? Email { get; set; }
}

public sealed class AccessProductDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    /// <summary>"360" or "asset"</summary>
    [JsonPropertyName("kit")] public string Kit { get; set; } = "";
}

public sealed class AccessRequestDto
{
    [JsonPropertyName("id")] public long Id { get; set; }
    /// <summary>pending | approved | rejected | withdrawn</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("product")] public AccessProductDto Product { get; set; } = new();
    [JsonPropertyName("requester")] public AccessRequesterDto Requester { get; set; } = new();
    [JsonPropertyName("justification")] public string Justification { get; set; } = "";
    [JsonPropertyName("access")] public string Access { get; set; } = "read";
    [JsonPropertyName("days")] public int Days { get; set; }
    [JsonPropertyName("created")] public DateTime Created { get; set; }
    [JsonPropertyName("decidedBy")] public string? DecidedBy { get; set; }
    [JsonPropertyName("decidedAt")] public DateTime? DecidedAt { get; set; }
    [JsonPropertyName("note")] public string? Note { get; set; }
    /// <summary>When the access ends (approved requests)</summary>
    [JsonPropertyName("expiry")] public DateTime? Expiry { get; set; }
    /// <summary>none | active | expiring | expired | revoked</summary>
    [JsonPropertyName("grantStatus")] public string GrantStatus { get; set; } = "none";
    [JsonPropertyName("grantId")] public Guid? GrantId { get; set; }
    /// <summary>The caller can approve or reject it</summary>
    [JsonPropertyName("canDecide")] public bool CanDecide { get; set; }
    [JsonPropertyName("mine")] public bool Mine { get; set; }
}

public sealed class DataGrantPrincipalDto
{
    /// <summary>user | role | department</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("detail")] public string? Detail { get; set; }
}

public sealed class DataGrantRowDto
{
    [JsonPropertyName("grantId")] public Guid GrantId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("product")] public AccessProductDto Product { get; set; } = new();
    [JsonPropertyName("principals")] public List<DataGrantPrincipalDto> Principals { get; set; } = new();
    /// <summary>read | elevated</summary>
    [JsonPropertyName("access")] public string Access { get; set; } = "read";
    [JsonPropertyName("permissions")] public List<string> Permissions { get; set; } = new();
    /// <summary>request | direct</summary>
    [JsonPropertyName("source")] public string Source { get; set; } = "direct";
    [JsonPropertyName("requestId")] public long? RequestId { get; set; }
    [JsonPropertyName("justification")] public string? Justification { get; set; }
    [JsonPropertyName("grantedBy")] public string GrantedBy { get; set; } = "";
    [JsonPropertyName("granted")] public DateTime Granted { get; set; }
    [JsonPropertyName("expiry")] public DateTime? Expiry { get; set; }
    [JsonPropertyName("lastUsed")] public DateTime? LastUsed { get; set; }
    /// <summary>active | expiring (within 7 days) | expired</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "active";
    [JsonPropertyName("canManage")] public bool CanManage { get; set; }
}

/// <summary>
/// Read-only data access by request: a person asks for read access to a data product (360 or asset) with a reason and a
/// duration; someone who can approve workflows and manage that product's access approves (a request grant is made for
/// the requester, ending on the approved date) or rejects it with a note. Requests are workflows of type "access", so
/// they show in Workflows too. Request grants are additive (<see cref="ResourceAccessEvaluator.IsRequestGrant"/>).
/// </summary>
public sealed class DataAccessRequests
{
    /// <summary>What "read-only data access" to a product means: see it, its insights, semantics, lineage, glossary and
    /// ontology, ask PulseIQ about it and query it. Nothing that changes it or its access.</summary>
    public static readonly string[] ReadKeys =
    {
        "productDetailsRead", "productInsightsRead", "productSemanticsRead", "productAIChat", "productQuery",
        "productLineageRead", "productOntologyRead", "productGlossaryRead",
    };

    private const int ExpiringWithinDays = 7;

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;
    private readonly IResourceAccessEvaluator _access;
    private readonly IResourceGrantService _grants;
    private readonly CollabMailService _mail;
    private readonly IConfiguration _cfg;
    private readonly ILogger<DataAccessRequests> _log;
    private readonly AccessPolicyOptions _policy;
    private readonly AccessTeamService? _teams;
    private readonly AccessEventLog _events;

    public DataAccessRequests(AppDbContext db, ICurrentUserContext current, IResourceAccessEvaluator access, IResourceGrantService grants,
        CollabMailService mail, IConfiguration cfg, ILogger<DataAccessRequests> log, IOptions<AccessPolicyOptions> policy, IServiceProvider services,
        AccessEventLog events)
    {
        _db = db; _current = current; _access = access; _grants = grants; _mail = mail; _cfg = cfg; _log = log; _policy = policy.Value;
        _teams = services.GetService(typeof(AccessTeamService)) as AccessTeamService;
        _events = events;
    }

    /// <summary>Records a request lifecycle step for the Audit tab: who did it (the current user), on which product, when.
    /// Never collapsed (every request counts); a failed write is logged by <see cref="AccessEventLog"/>, never thrown.</summary>
    private Task AuditAsync(WorkflowDB w, string action, string detail, Guid? grantId, CancellationToken ct) =>
        _events.WriteAsync(_current.CompanyId, ResourceGrantKinds.Product, w.ProductId.ToString(CultureInfo.InvariantCulture), _current.UserId,
            action, true, "change", grantId, detail, collapse: false, ct);

    private int MaxDays => Math.Max(1, _policy.DataProducts.MaxReadDays);
    private int DefaultDays => Math.Clamp(_policy.DataProducts.DefaultReadDays, 1, MaxDays);

    /// <summary>Longest read access for a product's sensitivity: Internal the policy's maximum (90), Confidential 30, Restricted 14.</summary>
    public int MaxDaysFor(string? sensitivity) => sensitivity switch
    {
        "restricted" => Math.Min(14, MaxDays),
        "confidential" => Math.Min(30, MaxDays),
        _ => MaxDays,
    };

    /// <summary>The request form's limits for one product (or the general ones).</summary>
    public async Task<(int DefaultDays, int MaxDays, string Sensitivity)> LimitsAsync(long? productId, CancellationToken ct)
    {
        var sens = productId == null ? null : await _db.Products.AsNoTracking().Where(p => p.Id == productId && p.CompanyId == _current.CompanyId).Select(p => p.Sensitivity).FirstOrDefaultAsync(ct);
        var max = MaxDaysFor(sens);
        return (Math.Min(DefaultDays, max), max, sens ?? "internal");
    }

    /// <summary>
    /// Can decide access requests in general: approve workflows and manage data-product access (the same right the grant
    /// service asks for). A product's owner can always decide requests for that product.
    /// </summary>
    public static bool IsApprover(ClaimsPrincipal user) =>
        JwtScopeClaims.HasScope(user, "workflows", "workflowApprove") && JwtScopeClaims.HasScope(user, "products", "productPermissionCreate");

    private static bool CanSeeAllGrants(ClaimsPrincipal user) =>
        IsApprover(user) || JwtScopeClaims.HasScope(user, "products", "productPermissionsList");

    // ------------------------------------------------------------------ requests

    public async Task<AccessRequestDto> CreateAsync(ClaimsPrincipal user, long productId, string? justification, int? days, CancellationToken ct)
    {
        var why = (justification ?? "").Trim();
        if (why.Length < 10) throw new DataAccessException(400, "Say why you need the access (at least a sentence).");
        if (why.Length > 2000) why = why[..2000];
        var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == _current.CompanyId, ct)
                      ?? throw new DataAccessException(404, "That data product doesn't exist.");
        var cap = MaxDaysFor(product.Sensitivity);
        var want = days ?? Math.Min(DefaultDays, cap);
        if (want < 1 || want > cap) throw new DataAccessException(400, $"Access to {product.Name} can be asked for 1 to {cap} days.");
        // anyone who can find the product (as on the Products list) may ask for it — the people who need
        // a request are exactly those without read access yet; restricted ones stay hidden unless listed for them
        var findable = !(product.Audience == "restricted" || product.Sensitivity == "restricted")
                       || await _access.HasProductPermissionAsync(productId, "productsList", user, ct)
                       || await _access.HasProductPermissionAsync(productId, "productDetailsRead", user, ct);
        if (!findable)
            throw new DataAccessException(404, "That data product doesn't exist.");
        if (await _access.HasProductPermissionAsync(productId, "productQuery", user, ct) && await _access.HasProductPermissionAsync(productId, "productAIChat", user, ct))
            throw new DataAccessException(409, $"You can already query and ask PulseIQ about {product.Name}.");
        if (await _db.Workflows.AnyAsync(w => w.CompanyId == _current.CompanyId && w.Type == "access" && w.Status == "pending"
                                              && w.OwnerId == _current.UserId && w.ProductId == productId, ct))
            throw new DataAccessException(409, $"You already have a request for {product.Name} waiting for approval.");

        var w = new WorkflowDB
        {
            CompanyId = _current.CompanyId, OwnerId = _current.UserId, ProductId = productId, Status = "pending",
            Type = "access", AccessLevel = "read", RequestedDays = want,
            Initiative = $"Read access to {product.Name}", Justification = why, Escalated = 0,
        };
        _db.Workflows.Add(w);
        await _db.SaveChangesAsync(ct);
        await AuditAsync(w, "request.create", $"request #{w.Id}: {want} days · {why}", null, ct);
        await NotifyOwnerAsync(w, product, ct);
        return (await MapAsync(user, new List<WorkflowDB> { w }, ct)).First();
    }

    /// <summary>The requests the caller may see: their own, and every request when they can approve.</summary>
    public async Task<List<AccessRequestDto>> ListAsync(ClaimsPrincipal user, string? status, bool mineOnly, CancellationToken ct)
    {
        var q = _db.Workflows.AsNoTracking().Where(w => w.CompanyId == _current.CompanyId && w.Type == "access");
        if (mineOnly) q = q.Where(w => w.OwnerId == _current.UserId);
        else if (!IsApprover(user))
        {
            var mine = _db.Products.Where(p => p.CompanyId == _current.CompanyId && p.OwnerId == _current.UserId).Select(p => p.Id);
            q = q.Where(w => w.OwnerId == _current.UserId || mine.Contains(w.ProductId));
        }
        if (!string.IsNullOrWhiteSpace(status) && status != "all") q = q.Where(w => w.Status == status);
        var rows = await q.OrderByDescending(w => w.Status == "pending").ThenByDescending(w => w.CreatedDate).Take(500).ToListAsync(ct);
        // someone else's request only for those who can decide it (the same check as approving)
        var decidable = await DecidableAsync(user, rows, ct);
        rows = rows.Where(w => w.OwnerId == _current.UserId || decidable.Contains(w.Id)).ToList();
        return await MapAsync(user, rows, ct, decidable);
    }

    /// <summary>The requests (of these) the caller may approve or reject: the product's owner, or an approver whose
    /// workflow approval also holds on that request.</summary>
    private async Task<HashSet<long>> DecidableAsync(ClaimsPrincipal user, IEnumerable<WorkflowDB> rows, CancellationToken ct)
    {
        var list = rows.Where(w => w.OwnerId != _current.UserId).ToList();
        if (list.Count == 0) return new();
        var pids = list.Select(w => w.ProductId).Distinct().ToList();
        var owned = (await _db.Products.AsNoTracking().Where(p => pids.Contains(p.Id) && p.OwnerId == _current.UserId).Select(p => p.Id).ToListAsync(ct)).ToHashSet();
        var ok = list.Where(w => owned.Contains(w.ProductId)).Select(w => w.Id).ToHashSet();
        var rest = list.Where(w => !ok.Contains(w.Id)).Select(w => w.Id.ToString(CultureInfo.InvariantCulture)).ToList();
        if (rest.Count > 0 && IsApprover(user))
        {
            var r = await _access.EvaluatePermissionsForManyAsync(ResourceGrantKinds.Workflow, rest, new[] { "workflowApprove" }, user, ct);
            foreach (var id in rest)
                if (r.TryGetValue(id, out var k) && k.TryGetValue("workflowApprove", out var yes) && yes) ok.Add(long.Parse(id, CultureInfo.InvariantCulture));
        }
        return ok;
    }

    /// <summary>Whether the caller decides any requests (an access approver, or the owner of a data product).</summary>
    public async Task<bool> DecidesAnyAsync(ClaimsPrincipal user, CancellationToken ct) =>
        IsApprover(user) || await _db.Products.AnyAsync(p => p.CompanyId == _current.CompanyId && p.OwnerId == _current.UserId, ct);

    /// <summary>Of these access requests, the ones the caller may see: their own and the ones they can decide.</summary>
    public async Task<HashSet<long>> VisibleAsync(ClaimsPrincipal user, List<WorkflowDB> rows, CancellationToken ct)
    {
        var ok = await DecidableAsync(user, rows, ct);
        foreach (var w in rows.Where(w => w.OwnerId == _current.UserId)) ok.Add(w.Id);
        return ok;
    }

    private async Task<WorkflowDB> RequestAsync(long id, CancellationToken ct) =>
        await _db.Workflows.FirstOrDefaultAsync(w => w.Id == id && w.CompanyId == _current.CompanyId && w.Type == "access", ct)
        ?? throw new DataAccessException(404, "That request doesn't exist.");

    private async Task EnsureCanDecideAsync(ClaimsPrincipal user, WorkflowDB w, CancellationToken ct)
    {
        if (w.OwnerId == _current.UserId) throw new DataAccessException(403, "You can't decide your own request.");
        if (!(await DecidableAsync(user, new[] { w }, ct)).Contains(w.Id))
            throw new DataAccessException(403, "Only the product's owner or an access approver can decide this request.");
        if (w.Status != "pending") throw new DataAccessException(409, $"This request is already {w.Status}.");
    }

    public async Task<AccessRequestDto> ApproveAsync(ClaimsPrincipal user, long id, DateTime? until, string? note, CancellationToken ct)
    {
        var w = await RequestAsync(id, ct);
        await EnsureCanDecideAsync(user, w, ct);
        var product = await _db.Products.AsNoTracking().FirstAsync(p => p.Id == w.ProductId, ct);
        var requester = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == w.OwnerId, ct);
        var now = DateTime.UtcNow;
        var end = (until ?? now.AddDays(w.RequestedDays ?? DefaultDays)).ToUniversalTime();
        if (end <= now) throw new DataAccessException(400, "The end date must be in the future.");
        var cap = MaxDaysFor(product.Sensitivity);
        if (end > now.AddDays(cap).AddHours(1)) throw new DataAccessException(400, $"Read access to {product.Name} can last at most {cap} days.");

        ResourceGrantDto grant;
        try
        {
            grant = await _grants.CreateAsync(ResourceGrantKinds.Product, w.ProductId.ToString(CultureInfo.InvariantCulture), new ResourceGrantWritePayload
            {
                Name = $"Read access for {requester.Name} (request #{w.Id})",
                Note = w.Justification,
                Expiry = end.ToString("o", CultureInfo.InvariantCulture),
                Permissions = ReadKeys.ToList(),
                Principals = new() { new GrantPrincipalInputDto { From = "user", Entity = w.OwnerId.ToString(CultureInfo.InvariantCulture) } },
            }, user, ct);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new DataAccessException(403, $"You can't give access to {product.Name}: you need to be able to manage its access. ({ex.Message})");
        }
        var gid = Guid.Parse(grant.Id);
        var row = await _db.ResourceGrants.FirstAsync(g => g.Id == gid, ct);
        row.Source = "request";
        row.RequestId = w.Id;
        var approver = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == _current.UserId, ct);
        w.Status = "approved";
        w.GrantId = gid;
        w.Approval = new WorkflowApprovalOperation
        {
            Created = now, Note = note, Expiry = row.Expiry,
            Owner = new UserLight { Id = approver.Id.ToString(CultureInfo.InvariantCulture), Name = approver.Name },
        };
        await _db.SaveChangesAsync(ct);
        await AuditAsync(w, "request.approve",
            $"request #{w.Id}: access until {row.Expiry?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC", gid, ct);
        await NotifyRequesterAsync(w, product, approver.Name, true, note, row.Expiry, ct);
        return (await MapAsync(user, new List<WorkflowDB> { w }, ct)).First();
    }

    public async Task<AccessRequestDto> RejectAsync(ClaimsPrincipal user, long id, string? note, CancellationToken ct)
    {
        var w = await RequestAsync(id, ct);
        await EnsureCanDecideAsync(user, w, ct);
        if (string.IsNullOrWhiteSpace(note)) throw new DataAccessException(400, "Say why the request is rejected; the requester sees it.");
        var product = await _db.Products.AsNoTracking().FirstAsync(p => p.Id == w.ProductId, ct);
        var approver = await _db.Users.AsNoTracking().FirstAsync(u => u.Id == _current.UserId, ct);
        w.Status = "rejected";
        w.Rejection = new WorkflowOperation
        {
            Created = DateTime.UtcNow, Note = note.Trim(),
            Owner = new UserLight { Id = approver.Id.ToString(CultureInfo.InvariantCulture), Name = approver.Name },
        };
        await _db.SaveChangesAsync(ct);
        await AuditAsync(w, "request.reject", $"request #{w.Id}: {note.Trim()}", null, ct);
        await NotifyRequesterAsync(w, product, approver.Name, false, note, null, ct);
        return (await MapAsync(user, new List<WorkflowDB> { w }, ct)).First();
    }

    /// <summary>The requester takes a pending request back.</summary>
    public async Task<AccessRequestDto> WithdrawAsync(ClaimsPrincipal user, long id, CancellationToken ct)
    {
        var w = await RequestAsync(id, ct);
        if (w.OwnerId != _current.UserId) throw new DataAccessException(403, "Only the person who asked can withdraw a request.");
        if (w.Status != "pending") throw new DataAccessException(409, $"This request is already {w.Status}.");
        w.Status = "withdrawn";
        await _db.SaveChangesAsync(ct);
        await AuditAsync(w, "request.withdraw", $"request #{w.Id}", null, ct);
        return (await MapAsync(user, new List<WorkflowDB> { w }, ct)).First();
    }

    private async Task<List<AccessRequestDto>> MapAsync(ClaimsPrincipal user, List<WorkflowDB> rows, CancellationToken ct, HashSet<long>? decidable = null)
    {
        decidable ??= await DecidableAsync(user, rows, ct);
        var pids = rows.Select(r => r.ProductId).Distinct().ToList();
        var products = await _db.Products.AsNoTracking().Where(p => pids.Contains(p.Id)).Select(p => new { p.Id, p.Name, p.Kit }).ToDictionaryAsync(p => p.Id, ct);
        var uids = rows.Select(r => r.OwnerId).Distinct().ToList();
        var people = await _db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).Select(u => new { u.Id, u.Name, u.Email }).ToDictionaryAsync(u => u.Id, ct);
        var gids = rows.Where(r => r.GrantId != null).Select(r => r.GrantId!.Value).ToList();
        var grants = await _db.ResourceGrants.AsNoTracking().Where(g => gids.Contains(g.Id)).Select(g => new { g.Id, g.Expiry, g.Status }).ToDictionaryAsync(g => g.Id, ct);
        var now = DateTime.UtcNow;
        var list = new List<AccessRequestDto>();
        foreach (var w in rows)
        {
            products.TryGetValue(w.ProductId, out var p);
            people.TryGetValue(w.OwnerId, out var u);
            var g = w.GrantId is Guid id && grants.TryGetValue(id, out var gg) ? gg : null;
            var decided = (WorkflowOperation?)w.Approval ?? w.Rejection;
            list.Add(new AccessRequestDto
            {
                Id = w.Id, Status = w.Status,
                Product = new AccessProductDto { Id = w.ProductId, Name = p?.Name ?? "", Kit = p?.Kit ?? "" },
                Requester = new AccessRequesterDto { Id = w.OwnerId, Name = u?.Name ?? "", Email = u?.Email },
                Justification = w.Justification ?? "", Access = w.AccessLevel ?? "read", Days = w.RequestedDays ?? DefaultDays,
                // stored as UTC in columns without a time zone: say so, or the browser reads them as local time
                Created = DateTime.SpecifyKind(w.CreatedDate, DateTimeKind.Utc), DecidedBy = decided?.Owner?.Name, DecidedAt = decided?.Created, Note = decided?.Note,
                Expiry = g?.Expiry is DateTime ends ? DateTime.SpecifyKind(ends, DateTimeKind.Utc) : null, GrantId = w.GrantId,
                GrantStatus = w.Status != "approved" ? "none" : g == null ? "revoked"
                    : g.Expiry != null && g.Expiry <= now ? "expired"
                    : g.Expiry != null && g.Expiry <= now.AddDays(ExpiringWithinDays) ? "expiring" : "active",
                CanDecide = decidable.Contains(w.Id) && w.Status == "pending" && w.OwnerId != _current.UserId,
                Mine = w.OwnerId == _current.UserId,
            });
        }
        return list;
    }

    // ------------------------------------------------------------------ who has access

    /// <summary>
    /// Every grant on data products (360s and assets): who holds it (people, roles, departments), the access level, how
    /// it was given (an approved request or directly), when it ends and when it was last used. Approvers and people who
    /// can list product access see all; anyone else sees the grants that name them.
    /// </summary>
    public async Task<List<DataGrantRowDto>> GrantsAsync(ClaimsPrincipal user, long? productId, CancellationToken ct)
    {
        var q = _db.ResourceGrants.AsNoTracking().Include(g => g.Permissions).Include(g => g.Principals)
            .Where(g => g.CompanyId == _current.CompanyId && g.ResourceKind == ResourceGrantKinds.Product);
        if (productId != null) q = q.Where(g => g.ResourceId == productId.Value.ToString(CultureInfo.InvariantCulture));
        var grants = await q.OrderByDescending(g => g.CreatedUtc).Take(2000).ToListAsync(ct);
        var all = CanSeeAllGrants(user);
        var me = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == _current.UserId, ct);
        if (!all)
            grants = grants.Where(g => g.Principals.Any(p => (p.PrincipalKind == "user" && p.PrincipalId == _current.UserId)
                                                             || (p.PrincipalKind == "role" && me != null && p.PrincipalId == me.RoleId))).ToList();

        var pids = grants.Select(g => long.TryParse(g.ResourceId, out var v) ? v : 0).Distinct().ToList();
        var products = await _db.Products.AsNoTracking().Where(p => pids.Contains(p.Id)).Select(p => new { p.Id, p.Name, p.Kit }).ToDictionaryAsync(p => p.Id, ct);
        var userIds = grants.SelectMany(g => g.Principals.Where(p => p.PrincipalKind == "user").Select(p => p.PrincipalId)).Concat(grants.Select(g => g.OwnerUserId)).Distinct().ToList();
        var users = await _db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).Select(u => new { u.Id, u.Name, u.Email }).ToDictionaryAsync(u => u.Id, ct);
        var roleIds = grants.SelectMany(g => g.Principals.Where(p => p.PrincipalKind == "role").Select(p => p.PrincipalId)).Distinct().ToList();
        var roles = await _db.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).Select(r => new { r.Id, r.Name }).ToDictionaryAsync(r => r.Id, ct);
        var deptIds = grants.SelectMany(g => g.Principals.Where(p => p.PrincipalKind == "department").Select(p => p.PrincipalId)).Distinct().ToList();
        var depts = await _db.Departments.AsNoTracking().Where(d => deptIds.Contains(d.Id)).Select(d => new { d.Id, d.Name }).ToDictionaryAsync(d => d.Id, ct);
        var reqIds = grants.Where(g => g.RequestId != null).Select(g => g.RequestId!.Value).ToList();
        var reasons = await _db.Workflows.AsNoTracking().Where(w => reqIds.Contains(w.Id)).Select(w => new { w.Id, w.Justification }).ToDictionaryAsync(w => w.Id, ct);
        var canManage = JwtScopeClaims.HasScope(user, "products", "productPermissionUpdate");
        var now = DateTime.UtcNow;

        var rows = new List<DataGrantRowDto>();
        if (all && productId == null)
            foreach (var d in await DepartmentsAsync(ct))
                foreach (var gr in d.Groups)
                    rows.Add(new DataGrantRowDto
                    {
                        Name = $"{gr.Name} · {d.Name}",
                        Product = new AccessProductDto { Id = 0, Name = $"{d.Name} products ({d.Products.Values.Sum()})", Kit = "department" },
                        Principals = new() { new DataGrantPrincipalDto { Kind = gr.Kind, Id = 0, Name = gr.Name, Detail = gr.Kind == "team" ? "team" : "role" } },
                        Access = gr.Level == "read" ? "read" : "find",
                        Permissions = (gr.Level == "read" ? ResourceAccessEvaluator.ProductDataReadKeys : ResourceAccessEvaluator.ProductDocsKeys).OrderBy(x => x).ToList(),
                        Source = "department", Status = "active", CanManage = false,
                        Justification = gr.Level == "read" ? "Reads the data of its Internal products; finds the others." : "Finds them and reads their docs; data by request.",
                    });
        return rows.Concat(grants.Select(g =>
        {
            var pid = long.TryParse(g.ResourceId, out var v) ? v : 0;
            products.TryGetValue(pid, out var p);
            return new DataGrantRowDto
            {
                GrantId = g.Id, Name = g.Name,
                Product = new AccessProductDto { Id = pid, Name = p?.Name ?? $"Product {pid}", Kit = p?.Kit ?? "" },
                Principals = g.Principals.Select(x => x.PrincipalKind switch
                {
                    "user" => new DataGrantPrincipalDto { Kind = "user", Id = x.PrincipalId, Name = users.TryGetValue(x.PrincipalId, out var u) ? u.Name : $"User {x.PrincipalId}", Detail = users.TryGetValue(x.PrincipalId, out var u2) ? u2.Email : null },
                    "role" => new DataGrantPrincipalDto { Kind = "role", Id = x.PrincipalId, Name = roles.TryGetValue(x.PrincipalId, out var r) ? r.Name : $"Role {x.PrincipalId}" },
                    _ => new DataGrantPrincipalDto { Kind = x.PrincipalKind, Id = x.PrincipalId, Name = depts.TryGetValue(x.PrincipalId, out var d) ? d.Name : $"{x.PrincipalKind} {x.PrincipalId}" },
                }).ToList(),
                Permissions = g.Permissions.Select(x => x.PermissionKey).OrderBy(x => x).ToList(),
                Access = TimeBoundAccessPolicy.IsElevated(ResourceGrantKinds.Product, g.Permissions.Select(x => x.PermissionKey)) ? "elevated" : "read",
                Source = ResourceAccessEvaluator.IsRequestGrant(g) ? "request" : "direct",
                RequestId = g.RequestId,
                Justification = g.RequestId is long rid && reasons.TryGetValue(rid, out var why) ? why.Justification : g.Note,
                GrantedBy = users.TryGetValue(g.OwnerUserId, out var by) ? by.Name : "",
                Granted = g.CreatedUtc, Expiry = g.Expiry, LastUsed = g.LastUsedUtc,
                Status = g.Expiry != null && g.Expiry <= now ? "expired" : g.Expiry != null && g.Expiry <= now.AddDays(ExpiringWithinDays) ? "expiring" : "active",
                CanManage = canManage,
            };
        })).ToList();
    }

    // ------------------------------------------------------------------ departments: groups tagged to them

    public sealed class DepartmentGroupDto
    {
        [JsonPropertyName("kind")] public string Kind { get; set; } = "role";
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        /// <summary>find | read</summary>
        [JsonPropertyName("level")] public string Level { get; set; } = "find";
    }
    public sealed class DepartmentDto
    {
        [JsonPropertyName("id")] public string Id { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("short")] public string? Short { get; set; }
        [JsonPropertyName("color")] public string? Color { get; set; }
        [JsonPropertyName("symbol")] public string? Symbol { get; set; }
        /// <summary>People assigned to this domain (their user record)</summary>
        [JsonPropertyName("people")] public int People { get; set; }
        [JsonPropertyName("products")] public Dictionary<string, int> Products { get; set; } = new();
        [JsonPropertyName("groups")] public List<DepartmentGroupDto> Groups { get; set; } = new();
    }

    /// <summary>Access managers tag groups to departments (the same right as managing data-product access).</summary>
    public static bool CanManageDepartments(ClaimsPrincipal user) => JwtScopeClaims.HasScope(user, "products", "productPermissionCreate");

    private async Task<Dictionary<string, string>> GroupNamesAsync(CancellationToken ct)
    {
        var names = (await _db.Roles.AsNoTracking().Where(r => r.CompanyId == _current.CompanyId).Select(r => new { r.Id, r.Name }).ToListAsync(ct))
            .ToDictionary(r => $"role:{r.Id}", r => r.Name);
        if (_teams != null)
            foreach (var t in await _teams.ListAsync(_current.CompanyId)) names[$"team:{t.Key}"] = t.Name;
        return names;
    }

    public async Task<List<DepartmentDto>> DepartmentsAsync(CancellationToken ct)
    {
        // the company's departments (Settings › Departments)
        var deps = ((await _db.Companies.AsNoTracking().Where(c => c.Id == _current.CompanyId).Select(c => c.Departments).FirstOrDefaultAsync(ct)) ?? new())
            .Where(d => !string.IsNullOrEmpty(d.Id)).OrderBy(d => d.Name).ToList();
        var tags = await _db.DepartmentGroups.AsNoTracking().Where(d => d.CompanyId == _current.CompanyId).ToListAsync(ct);
        var prods = await _db.Products.AsNoTracking().Where(p => p.CompanyId == _current.CompanyId && p.Department != null)
            .Select(p => new { p.Department, p.Sensitivity }).ToListAsync(ct);
        var people = await _db.Users.AsNoTracking().Where(u => u.CompanyId == _current.CompanyId && u.Kind != "service" && u.DepartmentId != null)
            .GroupBy(u => u.DepartmentId!).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var names = await GroupNamesAsync(ct);
        return deps.Select(d => new DepartmentDto
        {
            Id = d.Id!, Name = d.Name, Short = d.Short, Color = d.Color, Symbol = d.Symbol, People = people.GetValueOrDefault(d.Id!),
            Products = prods.Where(p => p.Department == d.Id).GroupBy(p => p.Sensitivity ?? "internal").ToDictionary(g => g.Key, g => g.Count()),
            Groups = tags.Where(t => t.DepartmentId == d.Id).Select(t => new DepartmentGroupDto
            {
                Kind = t.GroupKind, Id = t.GroupId, Level = t.Level,
                Name = names.TryGetValue($"{t.GroupKind}:{t.GroupId}", out var n) ? n : t.GroupId,
            }).OrderBy(g => g.Name).ToList(),
        }).ToList();
    }

    // ------------------------------------------------------------------ access state (the "access needed" panel)

    public sealed class AccessStateDto
    {
        /// <summary>ok | not-found | technical | confidential | restricted | no-data-role | pending | ended</summary>
        [JsonPropertyName("state")] public string State { get; set; } = "ok";
        [JsonPropertyName("canRead")] public bool CanRead { get; set; }
        [JsonPropertyName("canRequest")] public bool CanRequest { get; set; }
        [JsonPropertyName("product")] public object? Product { get; set; }
        [JsonPropertyName("owner")] public object? Owner { get; set; }
        [JsonPropertyName("maxDays")] public int MaxDays { get; set; }
        [JsonPropertyName("request")] public object? Request { get; set; }
        [JsonPropertyName("endedAt")] public DateTime? EndedAt { get; set; }
    }

    /// <summary>
    /// Why the caller can't read a data product's (or a table's) data, and what they can do: request it, see their pending
    /// request, or ask the owner. Hidden products answer "not-found" without details (their existence isn't confirmed).
    /// </summary>
    public async Task<AccessStateDto> StateAsync(ClaimsPrincipal user, long? productId, string? tableId, CancellationToken ct)
    {
        var co = _current.CompanyId;
        ProductDB? product = null;
        if (productId is long pid)
            product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid && p.CompanyId == co, ct);
        else if (!string.IsNullOrWhiteSpace(tableId))
        {
            var key = tableId!.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? tableId[6..] : tableId;
            var assets = await _db.Products.AsNoTracking().Where(p => p.CompanyId == co && p.RepositoryId == key).ToListAsync(ct);
            // the asset the caller can find, preferring one they could request
            foreach (var a in assets)
                if (await _access.HasProductPermissionAsync(a.Id, "productDetailsRead", user, ct) || await _access.HasProductPermissionAsync(a.Id, "productsList", user, ct)) { product = a; break; }
            if (product == null && assets.Count == 0)
            {
                // a table no data product is built on: only technical access applies
                var tech = await _access.HasRepositoryPermissionAsync(key, "repositoryQuery", user, ct);
                return new AccessStateDto { State = tech ? "ok" : "technical", CanRead = tech };
            }
        }
        // findable = listed for them (General access Restricted keeps "productsList" open) or its page opens: the same
        // rule as creating a request, so a product the 403 body offers to request is requestable here too
        if (product == null || !(await _access.HasProductPermissionAsync(product.Id, "productsList", user, ct)
                                 || await _access.HasProductPermissionAsync(product.Id, "productDetailsRead", user, ct)))
            return new AccessStateDto { State = "not-found" };

        var canRead = await _access.HasProductPermissionAsync(product.Id, "productQuery", user, ct);
        // a table opened in Explorer also needs technical access to tables (data products are the business path)
        var noTech = !string.IsNullOrWhiteSpace(tableId)
                     && !await _access.HasRepositoryPermissionAsync(product.RepositoryId ?? "", "repositoryQuery", user, ct);
        var deps = (await _db.Companies.AsNoTracking().Where(c => c.Id == co).Select(c => c.Departments).FirstOrDefaultAsync(ct)) ?? new();
        var dep = deps.FirstOrDefault(d => d.Id == product.Department);
        var sens = product.Sensitivity ?? "internal";
        var owner = await _db.Users.AsNoTracking().Where(u => u.Id == product.OwnerId).Select(u => new { id = u.Id, name = u.Name, email = u.Email }).FirstOrDefaultAsync(ct);
        var dto = new AccessStateDto
        {
            CanRead = canRead,
            Product = new
            {
                id = product.Id, name = product.Name, kit = product.Kit, sensitivity = sens,
                domain = dep == null ? null : new { id = dep.Id, name = dep.Name, symbol = dep.Symbol, color = dep.Color },
            },
            Owner = owner,
            MaxDays = MaxDaysFor(product.Sensitivity),
        };
        if (noTech) { dto.State = "technical"; dto.CanRead = false; return dto; }
        if (canRead) return dto;

        var pending = await _db.Workflows.AsNoTracking()
            .Where(w => w.CompanyId == co && w.Type == "access" && w.OwnerId == _current.UserId && w.ProductId == product.Id && w.Status == "pending")
            .OrderByDescending(w => w.CreatedDate).FirstOrDefaultAsync(ct);
        if (pending != null)
        {
            dto.State = "pending";
            dto.Request = new { id = pending.Id, created = DateTime.SpecifyKind(pending.CreatedDate, DateTimeKind.Utc), days = pending.RequestedDays };
            return dto;
        }
        var last = await _db.Workflows.AsNoTracking()
            .Where(w => w.CompanyId == co && w.Type == "access" && w.OwnerId == _current.UserId && w.ProductId == product.Id && w.Status == "approved")
            .OrderByDescending(w => w.CreatedDate).FirstOrDefaultAsync(ct);
        dto.CanRequest = product.OwnerId != _current.UserId;
        if (last != null)
        {
            var grant = last.GrantId is Guid gid ? await _db.ResourceGrants.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gid, ct) : null;
            dto.State = "ended";
            dto.EndedAt = grant?.Expiry is DateTime e ? DateTime.SpecifyKind(e, DateTimeKind.Utc) : null;
            return dto;
        }
        dto.State = sens switch { "restricted" => "restricted", "confidential" => "confidential", _ => "no-data-role" };
        return dto;
    }

    // ------------------------------------------------------------------ domains (the company's list: Company › Domains)

    /// <summary>Creating, renaming and deleting domains: the company settings right.</summary>
    public static bool CanManageDomains(ClaimsPrincipal user) => JwtScopeClaims.HasScope(user, "company", "companyUpdate");

    public sealed class DomainInput
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("short")] public string? Short { get; set; }
        [JsonPropertyName("symbol")] public string? Symbol { get; set; }
        [JsonPropertyName("color")] public string? Color { get; set; }
    }

    private async Task<CompanyDB> CompanyAsync(CancellationToken ct) =>
        await _db.Companies.FirstAsync(c => c.Id == _current.CompanyId, ct);

    private static string Clean(string? s, int max) { var t = (s ?? "").Trim(); return t.Length > max ? t[..max] : t; }

    public async Task<DepartmentDto> CreateDomainAsync(ClaimsPrincipal user, DomainInput input, CancellationToken ct)
    {
        if (!CanManageDomains(user)) throw new DataAccessException(403, "Only people who manage company settings can add domains.");
        var name = Clean(input.Name, 80);
        if (name.Length == 0) throw new DataAccessException(400, "Give the domain a name.");
        var company = await CompanyAsync(ct);
        var list = company.Departments?.ToList() ?? new();
        if (list.Any(d => string.Equals(d.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            throw new DataAccessException(409, $"There's already a domain called {name}.");
        var d = new ValuePulse.Backend.Models.API.Settings.Department
        {
            Id = "vp_" + Guid.NewGuid(), Name = name,
            Short = Clean(input.Short, 8).ToUpperInvariant() is { Length: > 0 } sh ? sh : new string(name.Where(char.IsLetter).Take(3).ToArray()).ToUpperInvariant(),
            Symbol = string.IsNullOrWhiteSpace(input.Symbol) ? "vp:i-[mdi--shape-outline]" : Clean(input.Symbol, 120),
            Color = string.IsNullOrWhiteSpace(input.Color) ? "oklch(70% 0.165 254.624)" : Clean(input.Color, 60),
        };
        list.Add(d);
        company.Departments = list;   // a new list, so EF writes the jsonb column
        await _db.SaveChangesAsync(ct);
        return (await DepartmentsAsync(ct)).First(x => x.Id == d.Id);
    }

    public async Task<DepartmentDto> UpdateDomainAsync(ClaimsPrincipal user, string id, DomainInput input, CancellationToken ct)
    {
        if (!CanManageDomains(user)) throw new DataAccessException(403, "Only people who manage company settings can change domains.");
        var company = await CompanyAsync(ct);
        var list = company.Departments?.ToList() ?? new();
        var d = list.FirstOrDefault(x => x.Id == id) ?? throw new DataAccessException(404, "That domain doesn't exist.");
        if (input.Name != null)
        {
            var name = Clean(input.Name, 80);
            if (name.Length == 0) throw new DataAccessException(400, "Give the domain a name.");
            if (list.Any(x => x.Id != id && string.Equals(x.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
                throw new DataAccessException(409, $"There's already a domain called {name}.");
            d.Name = name;
        }
        if (input.Short != null) d.Short = Clean(input.Short, 8).ToUpperInvariant();
        if (!string.IsNullOrWhiteSpace(input.Symbol)) d.Symbol = Clean(input.Symbol, 120);
        if (!string.IsNullOrWhiteSpace(input.Color)) d.Color = Clean(input.Color, 60);
        company.Departments = list.Select(x => x).ToList();
        await _db.SaveChangesAsync(ct);
        return (await DepartmentsAsync(ct)).First(x => x.Id == id);
    }

    /// <summary>Deletes a domain nothing uses: no data products and no people in it (move them first); its group tags go with it.</summary>
    public async Task DeleteDomainAsync(ClaimsPrincipal user, string id, CancellationToken ct)
    {
        if (!CanManageDomains(user)) throw new DataAccessException(403, "Only people who manage company settings can delete domains.");
        var company = await CompanyAsync(ct);
        var list = company.Departments?.ToList() ?? new();
        var d = list.FirstOrDefault(x => x.Id == id) ?? throw new DataAccessException(404, "That domain doesn't exist.");
        var products = await _db.Products.CountAsync(p => p.CompanyId == _current.CompanyId && p.Department == id, ct);
        var people = await _db.Users.CountAsync(u => u.CompanyId == _current.CompanyId && u.DepartmentId == id, ct);
        if (products > 0 || people > 0)
            throw new DataAccessException(409, $"{d.Name} still has {(products > 0 ? $"{products} data product{(products == 1 ? "" : "s")}" : "")}{(products > 0 && people > 0 ? " and " : "")}{(people > 0 ? $"{people} {(people == 1 ? "person" : "people")}" : "")}. Move them to another domain first.");
        list.Remove(d);
        company.Departments = list;
        _db.DepartmentGroups.RemoveRange(await _db.DepartmentGroups.Where(x => x.CompanyId == _current.CompanyId && x.DepartmentId == id).ToListAsync(ct));
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Replaces the groups tagged to a department.</summary>
    public async Task<DepartmentDto> SetDepartmentGroupsAsync(ClaimsPrincipal user, string departmentId, List<DepartmentGroupDto> groups, CancellationToken ct)
    {
        if (!CanManageDepartments(user)) throw new DataAccessException(403, "Only access managers can tag groups to departments.");
        var deps = (await _db.Companies.AsNoTracking().Where(c => c.Id == _current.CompanyId).Select(c => c.Departments).FirstOrDefaultAsync(ct)) ?? new();
        if (!deps.Any(d => d.Id == departmentId)) throw new DataAccessException(404, "That department doesn't exist.");
        var names = await GroupNamesAsync(ct);
        foreach (var g in groups)
        {
            if (g.Kind is not ("role" or "team")) throw new DataAccessException(400, "A group is a role or a team.");
            if (g.Level is not ("find" or "read")) throw new DataAccessException(400, "The level is find or read.");
            if (!names.ContainsKey($"{g.Kind}:{g.Id}")) throw new DataAccessException(400, $"That {g.Kind} doesn't exist.");
        }
        var old = await _db.DepartmentGroups.Where(d => d.CompanyId == _current.CompanyId && d.DepartmentId == departmentId).ToListAsync(ct);
        _db.DepartmentGroups.RemoveRange(old);
        foreach (var g in groups.GroupBy(x => (x.Kind, x.Id)).Select(x => x.Last()))
            _db.DepartmentGroups.Add(new DepartmentGroupDb { CompanyId = _current.CompanyId, DepartmentId = departmentId, GroupKind = g.Kind, GroupId = g.Id, Level = g.Level, CreatedBy = _current.UserId });
        await _db.SaveChangesAsync(ct);
        return (await DepartmentsAsync(ct)).First(d => d.Id == departmentId);
    }

    private async Task<ResourceGrantDb> GrantAsync(Guid grantId, CancellationToken ct) =>
        await _db.ResourceGrants.AsNoTracking().FirstOrDefaultAsync(g => g.Id == grantId && g.CompanyId == _current.CompanyId && g.ResourceKind == ResourceGrantKinds.Product, ct)
        ?? throw new DataAccessException(404, "That access doesn't exist.");

    /// <summary>A new end date (extend, or end it sooner); the grant service applies the product access policy.</summary>
    public async Task ExtendAsync(ClaimsPrincipal user, Guid grantId, DateTime until, CancellationToken ct)
    {
        var g = await GrantAsync(grantId, ct);
        if (until.ToUniversalTime() <= DateTime.UtcNow) throw new DataAccessException(400, "Pick a date in the future (use Remove to end it now).");
        _ = await _grants.SetExpiryAsync(g.ResourceKind, g.ResourceId, g.Id, until.ToUniversalTime(), user, ct)
            ?? throw new DataAccessException(404, "That access doesn't exist.");
    }

    public async Task RevokeAsync(ClaimsPrincipal user, Guid grantId, CancellationToken ct)
    {
        var g = await GrantAsync(grantId, ct);
        if (!await _grants.DeleteAsync(g.ResourceKind, g.ResourceId, g.Id, user, ct)) throw new DataAccessException(404, "That access doesn't exist.");
        // the requester's "Access approved" email is outdated now: "Needs your attention" looks again (it leaves it out)
        foreach (var owner in await _db.Workflows.AsNoTracking().Where(w => w.GrantId == grantId).Select(w => w.OwnerId).Distinct().ToListAsync(ct))
            ValuePulse.Backend.API.Services.Connectors.AttentionService.Forget(owner);
    }

    // ------------------------------------------------------------------ email (CollabIQ mail, best effort)

    private string App => (_cfg["Collab:AppUrl"] ?? "").TrimEnd('/');
    private static string E(string? s) => WebUtility.HtmlEncode(s ?? "");

    private async Task<string?> MailboxOfAsync(long userId, CancellationToken ct)
    {
        var a = await _mail.AddressAsync(_current.CompanyId, userId, ct);
        if (a != null) return a;
        await _mail.MailboxAsync(_current.CompanyId, userId, true, null, ct);
        return await _mail.AddressAsync(_current.CompanyId, userId, ct);
    }

    private static string Card(string headline, string intro, string product, string? quote, string button, string href) =>
        "<div style=\"font-family:Arial,Helvetica,sans-serif;color:#202124;max-width:560px;margin:0 auto;border:1px solid #dadce0;border-radius:8px;padding:28px 32px\">"
        + $"<h2 style=\"font-weight:400;font-size:22px;margin:0 0 16px\">{headline}</h2>"
        + $"<p style=\"font-size:14px;line-height:20px;margin:0 0 16px\">{intro}</p>"
        + $"<div style=\"border:1px solid #dadce0;border-radius:6px;padding:12px 14px;margin:0 0 16px;font-size:14px\"><b>{E(product)}</b></div>"
        + (string.IsNullOrWhiteSpace(quote) ? "" : $"<blockquote style=\"margin:0 0 18px;padding:10px 14px;background:#f1f3f4;border-radius:6px;font-size:14px;white-space:pre-wrap\">{E(quote)}</blockquote>")
        + $"<a href=\"{E(href)}\" style=\"display:inline-block;background:#1a73e8;color:#fff;text-decoration:none;padding:9px 24px;border-radius:4px;font-size:14px;font-weight:500\">{button}</a>"
        + "<p style=\"color:#5f6368;font-size:12px;margin:22px 0 0\">Sent by ValuePulse access requests.</p></div>";

    private async Task SendAsync(long fromUserId, long toUserId, string subject, string html, CancellationToken ct)
    {
        if (toUserId == fromUserId) return;
        try
        {
            var from = await MailboxOfAsync(fromUserId, ct);
            var to = await MailboxOfAsync(toUserId, ct);
            if (from == null || to == null) return;
            await _mail.SendAsync(_current.CompanyId, fromUserId, new CollabSendInput { Automated = true,To = new() { to }, Subject = subject, Html = html }, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Access request: email to {User} not sent: {Message}", toUserId, ex.Message);
        }
    }

    /// <summary>The product's owner hears of a new request (everyone who approves sees it in Access requests).</summary>
    private async Task NotifyOwnerAsync(WorkflowDB w, ProductDB product, CancellationToken ct)
    {
        var who = await _db.Users.AsNoTracking().Where(u => u.Id == w.OwnerId).Select(u => u.Name).FirstOrDefaultAsync(ct) ?? "Someone";
        await SendAsync(w.OwnerId, product.OwnerId, $"Access request: {product.Name}",
            Card($"{E(who)} asks for read access", $"{E(who)} asks for <b>read-only</b> access for <b>{w.RequestedDays} days</b> to:",
                product.Name, w.Justification, "Review the request", $"{App}/access/requests?id={w.Id}"), ct);
    }

    private async Task NotifyRequesterAsync(WorkflowDB w, ProductDB product, string approver, bool approved, string? note, DateTime? until, CancellationToken ct)
    {
        var html = approved
            ? Card("Your access request was approved", $"{E(approver)} approved read-only access until <b>{until:MMMM d, yyyy}</b> to:", product.Name, note, "Open your access", $"{App}/access/requests")
            : Card("Your access request was declined", $"{E(approver)} declined your request for read access to:", product.Name, note, "See your requests", $"{App}/access/requests");
        await SendAsync(_current.UserId, w.OwnerId, approved ? $"Access approved: {product.Name}" : $"Access declined: {product.Name}", html, ct);
    }
}
