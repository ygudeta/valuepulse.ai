using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Governance;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>
/// Access management → Agents, and the directory API an external agent factory syncs with. Same permissions as
/// integrations: seeing needs the users or roles list, changing needs role administration, and nobody can give an
/// agent (or issue credentials for one with) permissions they don't hold.
/// </summary>
[ApiController]
[Route("access/agents")]
public sealed partial class AgentsController : ControllerBase
{
    public static readonly string[] Voices = { "af_heart", "am_michael", "bf_emma", "bm_george" };
    private const string BlobContainer = "maincontainer";
    // creating and editing take turns in this process, so two syncs at once can't end with one name on two agents;
    // external ids are also kept unique by the database, across API instances (see SaveProfileAsync)
    private static readonly SemaphoreSlim WriteGate = new(1, 1);

    private readonly AppDbContext _db;
    private readonly ServicePrincipalService _sp;
    private readonly ICurrentUserContext _current;
    private readonly AccessEventLog _audit;
    private readonly AzureBlobStorage _blob;
    private readonly IAgentProfileStore _profiles;
    private readonly IAgentAccess _access;
    private readonly AgentSpend _spend;
    private readonly IAgentHiringStore? _hiring;
    private readonly AgentBudgetService _budgets;
    private readonly ValuePulse.Backend.API.Services.Approvals.ApprovalService? _approvals;
    private const decimal MaxDailyBudget = 100_000m;

    // blob is only passed by tests (a fake store); in the app it is not registered, so the real store is used
    public AgentsController(AppDbContext db, ServicePrincipalService sp, ICurrentUserContext current, AccessEventLog audit, IAgentProfileStore profiles,
        IAgentAccess access, AzureBlobStorage? blob = null, AgentSpend? spend = null, IAgentHiringStore? hiring = null,
        AgentBudgetService? budgets = null, ValuePulse.Backend.API.Services.Approvals.ApprovalService? approvals = null)
    {
        _hiring = hiring;
        _spend = spend ?? new AgentSpend(db, profiles);
        _budgets = budgets ?? new AgentBudgetService(db, _spend, profiles, audit);
        _approvals = approvals;
        _access = access;
        _profiles = profiles;
        _db = db;
        _sp = sp;
        _current = current;
        _audit = audit;
        _blob = blob ?? new AzureBlobStorage(ContainerNames.maincontainer);
    }

    public sealed record CreatePayload(string? Name, string? Title, long RoleId, long? ResponsibleUserId, string? Responsibilities = null,
        string? Voice = null, string? ExternalId = null, int? SecretDays = null, long? ManagerId = null, string? DepartmentId = null,
        decimal? DailyBudgetUsd = null,
        // hired from the role catalog: with RoleId 0 the team's "Agent · <team>" role is used (created on first use)
        string? CatalogKey = null, string? Team = null, AgentSkillProfile? Skills = null, string? Charter = null, string? Model = null,
        List<string>? Triggers = null, long? SupervisorUserId = null);
    public sealed record UpdatePayload(string? Name = null, string? Title = null, long? RoleId = null, long? ResponsibleUserId = null,
        string? Responsibilities = null, string? Voice = null, string? ExternalId = null, string? Status = null,
        // ManagerId 0 (back to the responsible person), DepartmentId "" and DailyBudgetUsd -1 clear the value
        long? ManagerId = null, string? DepartmentId = null, decimal? DailyBudgetUsd = null, long? SupervisorUserId = null);
    public sealed record AvatarPayload(string? Image);
    public sealed record SecretPayload(string? Label, int? Days);

    public sealed record RoleRef(string Id, string? Name, IReadOnlyList<string> Areas);
    public sealed record PersonRef(string Id, string Name, bool Active);
    public sealed record SecretRow(Guid Id, string Label, string Hint, DateTime CreatedAt, DateTime ExpiresAt, DateTime? LastUsedAt, string State);
    public sealed record ActivityRow(DateTime At, string Event, string Actor, string? Detail);
    public sealed record AgentDto(string Id, string ClientId, string Name, string ShortName, string Title, RoleRef Role, PersonRef? Responsible,
        bool NeedsResponsible, string Responsibilities, string? Voice, string? ExternalId, string? Image, string Status, DateTime CreatedAt,
        DateTime? LastUsedAt, IReadOnlyList<SecretRow> Secrets, IReadOnlyList<string> ExtraAreas, IReadOnlyList<ActivityRow>? Activity = null,
        string? ManagerId = null, string? ManagerName = null, string? DepartmentId = null, string? Department = null, decimal? DailyBudgetUsd = null,
        decimal SpentTodayUsd = 0, decimal SpentMonthUsd = 0, string BudgetState = "none", string? PausedReason = null,
        IReadOnlyDictionary<string, string>? Source = null, AgentAbout? About = null, PersonRef? Supervisor = null);
    public sealed record AgentAbout(string? Charter, string? PlatformWork, IReadOnlyList<string> TrendTopics, IReadOnlyList<string> TrendSources,
        IReadOnlyList<string> Triggers);
    public sealed record OrgNode(string Id, string Name, string Kind, string Title, string? Department, string? ManagerId, string? Status);

    private bool CanView => DirectoryGuard.Has(User, "users", "usersList") || DirectoryGuard.Has(User, "roles", "rolesList");
    // fleet changes are for signed-in people: a service account is refused even when its role can manage roles
    private bool CanEdit => DirectoryGuard.Has(User, "roles", "roleUpdate")
        && !_db.Users.Any(u => u.Id == _current.UserId && u.Kind == "service");
    private IActionResult NoView() => StatusCode(403, new { message = "You don't have access to agents." });
    private IActionResult NoEdit() => StatusCode(403, new { message = "Only people who manage roles can change agents." });
    private IActionResult Bad(string message) => BadRequest(new { message });

    private Task<UserDB?> FindAsync(long id) => AgentRules.Agents(_db, _current.CompanyId).FirstOrDefaultAsync(u => u.Id == id);

    /// <summary>Everything the agent's token can carry: all it holds, minus what no agent may ever use.</summary>
    private async Task<Dictionary<string, List<string>>> HeldAsync(long userId) =>
        (await _access.ScopesAsync(userId))
            .ToDictionary(kv => kv.Key, kv => kv.Value.Where(p => !AgentRules.IsForbidden(kv.Key, p)).ToList())
            .Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value);

    /// <summary>
    /// The agent must hold nothing the caller lacks (no escalation through an agent), wherever it got it: role, team,
    /// additional role or added permission.
    /// </summary>
    private async Task<IActionResult?> AboveYouAsync(UserDB agent)
    {
        return DirectoryGuard.Missing(User, await HeldAsync(agent.Id)).Count == 0 ? null
            : StatusCode(403, new { message = "This agent holds permissions you don't have, so you can't change it." });
    }

    private async Task<string?> RoleProblemAsync(long roleId)
    {
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == roleId && r.CompanyId == _current.CompanyId);
        if (role == null || !AgentRules.IsAgentRole(role.Name)) return "Pick one of your company's agent roles (their names start with \"Agent · \").";
        var admin = AgentRules.Forbidden(role.Scopes);
        if (admin.Count > 0) return $"An agent can't administer users, roles or the company, and \"{role.Name}\" can ({string.Join(", ", admin.Take(4))}). Pick another agent role.";
        var missing = DirectoryGuard.Missing(User, role.Scopes);
        return missing.Count == 0 ? null : $"You can't give an agent permissions you don't have yourself ({string.Join(", ", missing.Take(5))}).";
    }

    private async Task<string?> ResponsibleProblemAsync(long? userId)
    {
        if (userId is not long id) return "Choose the person responsible for this agent.";
        return await IsActivePersonAsync(id) ? null : "The responsible person must be an active person in your company.";
    }

    private Task<bool> IsActivePersonAsync(long id) =>
        _db.Users.AnyAsync(u => u.Id == id && u.CompanyId == _current.CompanyId && u.Kind != "service" && u.Kind != "support" && u.Status == "active");

    /// <summary>The supervisor is optional (0 or nothing means none): they see the agent's approval requests.</summary>
    private async Task<string?> SupervisorProblemAsync(long? userId) =>
        userId is not > 0 || await IsActivePersonAsync(userId.Value) ? null : "The supervisor must be an active person in your company.";

    private async Task<PersonRef?> PersonAsync(long? userId)
    {
        if (userId is not long id) return null;
        var person = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.CompanyId == _current.CompanyId && u.Kind != "service" && u.Kind != "support");
        return person == null ? null : new PersonRef(person.Id.ToString(), person.Name, string.Equals(person.Status, "active", StringComparison.OrdinalIgnoreCase));
    }

    private static string? FieldProblem(string? name, string? title, string? responsibilities, string? voice, string? externalId)
    {
        if (name != null && (name.Length is 0 or > 60 || name.Contains('·') || AgentRules.IsAgentName(name))) return "Enter a short name (up to 60 characters), without \"·\" or \"(AI agent)\".";
        if (title != null && (title.Length is 0 or > 80 || title.Contains('·'))) return "Enter a title (up to 80 characters), without \"·\".";
        if (responsibilities is { Length: > 2000 }) return "Keep the responsibilities under 2,000 characters.";
        if (!string.IsNullOrEmpty(voice) && !Voices.Contains(voice)) return "Pick one of the listed voices.";
        if (externalId is { Length: > 100 }) return "The external id is limited to 100 characters.";
        return null;
    }

    private async Task<AgentDto> DtoAsync(UserDB user, bool activity = false)
    {
        var co = _current.CompanyId;
        var sp = await _db.ServicePrincipals.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == user.Id && p.CompanyId == co);
        var profile = (await _profiles.ForCompanyAsync(co)).GetValueOrDefault(user.Id);
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId && r.CompanyId == co);
        var responsible = await PersonAsync(sp?.OwnerUserId);
        var now = DateTime.UtcNow;
        var secrets = (await _db.ServicePrincipalSecrets.AsNoTracking().Where(s => s.UserId == user.Id && s.CompanyId == co).OrderByDescending(s => s.CreatedAt).ToListAsync())
            .Select(s => new SecretRow(s.Id, s.Label, "…" + s.Hint, s.CreatedAt, s.ExpiresAt, s.LastUsedAt,
                s.RevokedAt != null ? "revoked" : s.ExpiresAt <= now ? "expired" : "active")).ToList();
        var (shortName, _) = AgentRules.Split(user.Name);
        var labels = GovernancePermissionDictionary.CreateScopes().ToDictionary(s => s.Key, s => s.Label);
        List<string> Named(IEnumerable<string> keys) => keys.Select(k => labels.GetValueOrDefault(k) ?? k).OrderBy(k => k).ToList();
        var areas = Named((role?.Scopes ?? new()).Where(kv => kv.Value.Any(p => !AgentRules.IsForbidden(kv.Key, p))).Select(kv => kv.Key));
        // areas where it holds more than its role gives, so whoever manages it sees that
        var extraAreas = Named((await HeldAsync(user.Id))
            .Where(kv => kv.Value.Any(p => role?.Scopes?.GetValueOrDefault(kv.Key)?.Contains(p) != true)).Select(kv => kv.Key));
        var managerId = profile?.ManagerId ?? sp?.OwnerUserId;
        var manager = managerId is long mid ? await _db.Users.AsNoTracking().Where(u => u.Id == mid && u.CompanyId == co).Select(u => u.Name).FirstOrDefaultAsync() : null;
        var department = profile?.DepartmentId is { } did ? (await DepartmentNamesAsync()).GetValueOrDefault(did) : null;
        var used = (await _spend.ForAsync(co, new[] { user.Id })).GetValueOrDefault(user.Id) ?? new AgentSpend.Used(0, 0);
        var retired = user.Status == AgentRules.Retired;
        var orphaned = !retired && responsible is not { Active: true };
        var status = retired ? AgentRules.Retired : user.Status == "active" && !orphaned ? "active" : "inactive";
        return new AgentDto(user.Id.ToString(), sp?.ClientId ?? "", user.Name, shortName, profile?.Title ?? "",
            new RoleRef(user.RoleId.ToString(), role?.Name, areas), responsible, responsible is not { Active: true },
            profile?.Responsibilities ?? "", profile?.Voice, profile?.ExternalId, AvatarImage.Url(_blob, user.Image), status,
            sp?.CreatedAt ?? user.CreatedDate, sp?.LastUsedAt, secrets, extraAreas, activity ? await ActivityAsync(user.Id) : null,
            managerId?.ToString(), manager, profile?.DepartmentId, department,profile?.DailyBudgetUsd, used.Today, used.Month,
            AgentSpend.State(profile?.DailyBudgetUsd, used.Today), orphaned ? "responsible_inactive" : null,
            activity && profile?.Source.Count > 0 ? profile.Source : null,
            activity && profile != null ? new AgentAbout(profile.Charter, profile.PlatformWork, profile.TrendTopics, profile.TrendSources, profile.Triggers) : null,
            await PersonAsync(sp?.SupervisorUserId));
    }

    /// <summary>The agent's history, newest first, as event codes the screen puts into words. Never a secret or token.</summary>
    private async Task<List<ActivityRow>> ActivityAsync(long userId)
    {
        var id = userId.ToString();
        var rows = await _db.AccessEvents.AsNoTracking()
            .Where(e => e.CompanyId == _current.CompanyId && e.ResourceKind == "serviceprincipal" && e.ResourceId == id)
            .OrderByDescending(e => e.AtUtc).Take(100).ToListAsync();
        var actors = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await _db.Users.AsNoTracking().Where(u => u.CompanyId == _current.CompanyId && actors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);
        return rows.Select(r =>
        {
            var (code, detail) = r.Action switch
            {
                "sp.create" => ("created", (string?)null),
                "sp.update" or "agent.update" => ("updated", null),
                "agent.deactivate" or "agent.pause" => ("deactivated", null),
                "agent.activate" or "agent.resume" => ("activated", null),
                "agent.hire" => ("hired", r.Detail),
                "agent.budget" => ("budget_changed", r.Detail),
                "agent.responsible" => ("responsible_changed", r.Detail),
                "agent.manager" => ("manager_changed", null),
                "agent.retire" => ("retired", null),
                "agent.skills" => ("skills_changed", null),
                "agent.import" => ("imported", null),
                "sp.secret.create" => ("secret_issued", r.Detail),
                "sp.secret.revoke" => ("secret_revoked", r.Detail),
                "sp.token" when r.Allowed => ("signed_in", null),
                "sp.token" => ("sign_in_refused", r.Via == "integration disabled" ? "agent deactivated" : r.Via),
                "sp.avatar.set" or "sp.avatar.remove" => ("picture_changed", null),
                _ => (r.Action, null),
            };
            return new ActivityRow(DateTime.SpecifyKind(r.AtUtc, DateTimeKind.Utc), code, r.UserId is long u ? names.GetValueOrDefault(u) ?? "" : "", detail);
        }).ToList();
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? externalId = null)
    {
        if (!CanView) return NoView();
        var users = await AgentRules.Agents(_db, _current.CompanyId).AsNoTracking().OrderBy(u => u.Name).ToListAsync();
        if (!string.IsNullOrEmpty(externalId))
        {
            var ids = (await _profiles.ForCompanyAsync(_current.CompanyId)).Values.Where(p => p.ExternalId == externalId).Select(p => p.UserId).ToHashSet();
            users = users.Where(u => ids.Contains(u.Id)).ToList();
        }
        var agents = new List<AgentDto>();
        foreach (var u in users) agents.Add(await DtoAsync(u));
        var departments = (await DepartmentNamesAsync()).OrderBy(d => d.Value).Select(d => new { id = d.Key, name = d.Value }).ToList();
        var limit = await LimitsAsync();
        var limits = new
        {
            agentLimit = limit.AgentLimit, agentsCounted = await CountedAgentsAsync(), monthlySpendUsd = limit.MonthlySpendUsd,
            spentMonthUsd = await _spend.CompanyMonthAsync(_current.CompanyId),
        };
        return Ok(new { agents, canEdit = CanEdit, tokenUrl = $"{Request.Scheme}://{Request.Host}/oauth/token", departments, limits });
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Get(long id)
    {
        if (!CanView) return NoView();
        return await FindAsync(id) is { } user ? Ok(await DtoAsync(user, activity: true)) : NotFound();
    }

    /// <summary>Onboards an agent with its first secret (shown once).</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePayload p)
    {
        if (!CanEdit) return NoEdit();
        var name = p.Name?.Trim() ?? "";
        var title = p.Title?.Trim() ?? "";
        var externalId = string.IsNullOrWhiteSpace(p.ExternalId) ? null : p.ExternalId.Trim();
        var responsibilities = p.Responsibilities?.Trim() ?? "";
        if (FieldProblem(name, title, responsibilities, p.Voice, externalId) is { } invalid) return Bad(invalid);
        var catalog = p.CatalogKey == null ? null : await CatalogRoleAsync(p.CatalogKey);
        if (p.CatalogKey != null && catalog == null) return Bad("That role is not in the catalog.");
        var team = p.Team ?? catalog?.Team;
        var roleId = p.RoleId;
        var byTeam = roleId == 0 && !string.IsNullOrWhiteSpace(team);
        if (byTeam)
        {
            if (team!.Trim().Length > 40) return Bad("Keep the team name under 40 characters.");
            if ((await TeamRoleAsync(team, create: false)).Problem is { } teamProblem) return Bad(teamProblem);
        }
        else if (await RoleProblemAsync(roleId) is { } roleProblem) return Bad(roleProblem);
        if (await ResponsibleProblemAsync(p.ResponsibleUserId) is { } personProblem) return Bad(personProblem);
        if (await SupervisorProblemAsync(p.SupervisorUserId) is { } supervisorProblem) return Bad(supervisorProblem);
        if (SkillsProblem(p.Skills) is { } skillsProblem) return Bad(skillsProblem);
        if (p.Charter is { Length: > 20_000 } || p.Model is { Length: > 100 } || p.Triggers is { Count: > 30 }) return Bad("The charter, model or triggers are too long.");
        if (await PlaceProblemAsync(null, p.ManagerId, p.DepartmentId, p.DailyBudgetUsd) is { } placeProblem) return Bad(placeProblem);

        var fullName = AgentRules.Compose(name, title);
        await WriteGate.WaitAsync();
        try
        {
            if (await ExistingAsync(externalId, fullName, except: null) is long existing)
                return Conflict(new { message = "This agent already exists.", id = existing.ToString() });
            if (await AgentLimitProblemAsync() is { } full) return Conflict(new { message = full });
            if (byTeam) roleId = (await TeamRoleAsync(team!, create: true)).RoleId;
            var created = await _sp.CreateAsync(_current.CompanyId, fullName, null, roleId, _current.UserId);
            created.Principal.OwnerUserId = p.ResponsibleUserId;
            created.Principal.SupervisorUserId = p.SupervisorUserId is > 0 ? p.SupervisorUserId : null;
            await _db.SaveChangesAsync();
            var holder = await SaveProfileAsync(new AgentProfileDoc
            {
                UserId = created.User.Id, CompanyId = _current.CompanyId, Title = title, Responsibilities = responsibilities,
                Voice = string.IsNullOrEmpty(p.Voice) ? null : p.Voice, ExternalId = externalId,
                ManagerId = p.ManagerId is > 0 ? p.ManagerId : null, DepartmentId = string.IsNullOrEmpty(p.DepartmentId) ? null : p.DepartmentId,
                DailyBudgetUsd = p.DailyBudgetUsd is >= 0 ? p.DailyBudgetUsd : null,
                // a copy: later changes to the catalog entry never change agents already hired
                Skills = p.Skills ?? (catalog == null ? null : System.Text.Json.JsonSerializer.Deserialize<AgentSkillProfile>(System.Text.Json.JsonSerializer.Serialize(catalog.Skills))),
                CatalogKey = catalog?.Key, Charter = p.Charter ?? catalog?.Charter, Model = p.Model,
                Triggers = (p.Triggers ?? catalog?.Triggers ?? new()).ToList(),
            });
            if (holder != null)
            {
                // another API instance onboarded this external id after our check: take back the account we just made
                // (it has no secret yet), so the sync ends with one agent
                _db.ServicePrincipals.Remove(created.Principal);
                _db.Users.Remove(created.User);
                await _db.SaveChangesAsync();
                await AuditAsync(created.User.Id, "agent.discard");
                return Conflict(new { message = "This agent already exists.", id = holder.Value.ToString() });
            }
            await AuditAsync(created.User.Id, "agent.hire", $"{fullName}, {Money(p.DailyBudgetUsd)}");
            var secret = await _sp.AddSecretAsync(created.User.Id, _current.CompanyId, "First secret", p.SecretDays ?? 180, _current.UserId);
            return Ok(new { agent = await DtoAsync(created.User), secret = secret.Value });
        }
        finally { WriteGate.Release(); }
    }

    /// <summary>
    /// Saves the profile unless another agent of the company holds its external id; then nothing is saved and that
    /// agent's id comes back. The store enforces this, so it holds however many API instances write at once.
    /// </summary>
    private async Task<long?> SaveProfileAsync(AgentProfileDoc profile)
    {
        var co = _current.CompanyId;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await _profiles.SaveAsync(profile);
                return null;
            }
            catch (DuplicateExternalIdException) when (attempt < 3)
            {
                var holder = (await _profiles.ForCompanyAsync(co)).Values.FirstOrDefault(x => x.ExternalId == profile.ExternalId && x.UserId != profile.UserId);
                if (holder == null) continue;
                if (await AgentRules.Agents(_db, co).AnyAsync(u => u.Id == holder.UserId)) return holder.UserId;
                // left behind by an account that is gone: free the id and try again
                holder.ExternalId = null;
                await _profiles.SaveAsync(holder);
            }
        }
    }

    private async Task RestoreProfileAsync(AgentProfileDoc before)
    {
        try { await _profiles.SaveAsync(before); }
        catch (DuplicateExternalIdException)
        {
            // another instance took the old external id in the meantime: restore the rest
            before.ExternalId = null;
            await _profiles.SaveAsync(before);
        }
    }

    private async Task<long?> ExistingAsync(string? externalId, string fullName, long? except)
    {
        if (externalId != null)
        {
            var holders = (await _profiles.ForCompanyAsync(_current.CompanyId)).Values.Where(x => x.ExternalId == externalId && x.UserId != except).Select(x => x.UserId).ToList();
            var taken = await AgentRules.Agents(_db, _current.CompanyId).Where(u => holders.Contains(u.Id)).Select(u => (long?)u.Id).FirstOrDefaultAsync();
            if (taken != null) return taken;
        }
        var lower = fullName.ToLower();
        return await AgentRules.Agents(_db, _current.CompanyId).Where(u => u.Name.ToLower() == lower && u.Id != except).Select(u => (long?)u.Id).FirstOrDefaultAsync();
    }

    [HttpPatch("{id:long}")]
    public async Task<IActionResult> Update(long id, [FromBody] UpdatePayload p)
    {
        if (!CanEdit) return NoEdit();
        await WriteGate.WaitAsync();
        try { return await UpdateInTurnAsync(id, p); }
        finally { WriteGate.Release(); }
    }

    private async Task<IActionResult> UpdateInTurnAsync(long id, UpdatePayload p)
    {
        var user = await FindAsync(id);
        var sp = await _db.ServicePrincipals.FirstOrDefaultAsync(x => x.UserId == id && x.CompanyId == _current.CompanyId);
        if (user == null || sp == null) return NotFound();
        if (user.Status == AgentRules.Retired) return Bad(IsRetired);
        if (await AboveYouAsync(user) is { } above) return above;

        var name = p.Name?.Trim();
        var title = p.Title?.Trim();
        var externalId = p.ExternalId?.Trim();
        var responsibilities = p.Responsibilities?.Trim();
        if (FieldProblem(name, title, responsibilities, p.Voice, externalId) is { } invalid) return Bad(invalid);
        var status = p.Status?.ToLowerInvariant();
        if (status != null && status is not ("active" or "inactive")) return Bad("Status must be active or inactive.");
        if (p.RoleId is long roleId && roleId != user.RoleId && await RoleProblemAsync(roleId) is { } roleProblem) return Bad(roleProblem);
        if (p.ResponsibleUserId is long person && person != sp.OwnerUserId && await ResponsibleProblemAsync(person) is { } personProblem) return Bad(personProblem);
        // an unchanged supervisor is not re-checked, so one who has since left does not block other edits
        if (p.SupervisorUserId != sp.SupervisorUserId && await SupervisorProblemAsync(p.SupervisorUserId) is { } supervisorProblem) return Bad(supervisorProblem);

        var profile = (await _profiles.ForCompanyAsync(_current.CompanyId)).GetValueOrDefault(id);
        // only what changes is checked: a form sends the stored manager and department back even after they are gone
        if (await PlaceProblemAsync(id, p.ManagerId == profile?.ManagerId ? null : p.ManagerId,
                p.DepartmentId == profile?.DepartmentId ? null : p.DepartmentId, p.DailyBudgetUsd) is { } placeProblem) return Bad(placeProblem);
        if (status == "active" && user.Status != "active" && await ResponsibleProblemAsync(p.ResponsibleUserId ?? sp.OwnerUserId) != null)
            return Bad("Assign an active responsible person before you resume this agent.");

        var (oldShort, oldTitle) = AgentRules.Split(user.Name);
        // an existing name is only rewritten when its name or title is what's being edited
        var fullName = user.Name;
        if ((name != null && name != oldShort) || (title != null && title != (profile?.Title ?? oldTitle)))
            fullName = AgentRules.Compose(name ?? oldShort, title ?? (profile?.Title is { Length: > 0 } t ? t : oldTitle));
        var newName = fullName != user.Name ? fullName : "";
        if (await ExistingAsync(string.IsNullOrEmpty(externalId) ? null : externalId, newName, except: id) is long other)
            return Conflict(new { message = "Another agent already has that name or external id.", id = other.ToString() });

        var changed = false;
        AgentProfileDoc? before = null; // put back if the account commit fails (an empty one if there was none)
        var managerChanged = p.ManagerId is long m && (m > 0 ? m : (long?)null) != profile?.ManagerId;
        var departmentChanged = p.DepartmentId != null && (p.DepartmentId.Length == 0 ? null : p.DepartmentId) != profile?.DepartmentId;
        var budgetChanged = p.DailyBudgetUsd is decimal b && (b >= 0 ? b : (decimal?)null) != profile?.DailyBudgetUsd;
        var words = title != null || responsibilities != null || p.Voice != null || externalId != null;
        if (words || managerChanged || departmentChanged || budgetChanged)
        {
            profile ??= new AgentProfileDoc { UserId = id, CompanyId = _current.CompanyId };
            before = profile.Copy();
            if (managerChanged) profile.ManagerId = p.ManagerId is > 0 ? p.ManagerId : null;
            if (departmentChanged) profile.DepartmentId = string.IsNullOrEmpty(p.DepartmentId) ? null : p.DepartmentId;
            if (budgetChanged) profile.DailyBudgetUsd = p.DailyBudgetUsd is >= 0 ? p.DailyBudgetUsd : null;
            if (title != null) profile.Title = title;
            if (responsibilities != null) profile.Responsibilities = responsibilities;
            if (p.Voice != null) profile.Voice = p.Voice.Length == 0 ? null : p.Voice;
            if (externalId != null) profile.ExternalId = externalId.Length == 0 ? null : externalId;
            // saved before anything else changes, so losing the external id to another instance changes nothing
            if (await SaveProfileAsync(profile) is long holder)
                return Conflict(new { message = "Another agent already has that name or external id.", id = holder.ToString() });
            changed = words || departmentChanged;
        }
        if (fullName != user.Name) { user.Name = fullName; changed = true; }
        if (p.RoleId is long newRole && newRole != user.RoleId) { user.RoleId = newRole; changed = true; }
        string? newResponsible = null;
        if (p.ResponsibleUserId is long newOwner && newOwner != sp.OwnerUserId)
        {
            sp.OwnerUserId = newOwner;
            newResponsible = await _db.Users.Where(u => u.Id == newOwner).Select(u => u.Name).FirstAsync();
        }
        string? supervisorChange = null;
        if (p.SupervisorUserId is long given && (given > 0 ? given : (long?)null) != sp.SupervisorUserId)
        {
            sp.SupervisorUserId = given > 0 ? given : null;
            supervisorChange = $"supervisor {sp.SupervisorUserId?.ToString() ?? "none"}";
            changed = true;
        }
        var statusChange = status != null && !string.Equals(status, user.Status, StringComparison.OrdinalIgnoreCase) ? status : null;
        if (statusChange != null) user.Status = statusChange;
        try { await _db.SaveChangesAsync(); }
        catch when (before != null)
        {
            // the profile lives in another store, so no transaction covers both: a failed request must change neither
            await RestoreProfileAsync(before);
            throw;
        }
        // tokens already issued are checked against this on their next request
        ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.Invalidate(id);
        if (changed) await AuditAsync(id, "agent.update", supervisorChange);
        if (newResponsible != null) await AuditAsync(id, "agent.responsible", newResponsible);
        if (managerChanged) await AuditAsync(id, "agent.manager");
        if (budgetChanged) await AuditAsync(id, "agent.budget", Money(p.DailyBudgetUsd));
        if (statusChange != null) await AuditAsync(id, statusChange == "active" ? "agent.resume" : "agent.pause");
        return Ok(await DtoAsync(user));
    }

    /// <summary>The company's departments (Settings › Departments) by id.</summary>
    private async Task<Dictionary<string, string>> DepartmentNamesAsync() =>
        ((await _db.Companies.AsNoTracking().Where(c => c.Id == _current.CompanyId).Select(c => c.Departments).FirstOrDefaultAsync()) ?? new())
            .Where(d => !string.IsNullOrEmpty(d.Id)).GroupBy(d => d.Id!).ToDictionary(g => g.Key, g => g.First().Name ?? g.Key);

    private const string IsRetired ="This agent is retired. Retiring is permanent: hire a new agent instead.";

    private static string Money(decimal? budget) => budget is decimal b && b >= 0
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"${b:0.00} a day") : "no daily budget";

    private Task AuditAsync(long id, string action, string? detail = null) =>
        _audit.WriteAsync(_current.CompanyId, "ServicePrincipal", id.ToString(), _current.UserId, action, true, "service", detail: detail, collapse: false);

    /// <summary>Manager (an active person or another agent, never in a loop), department and budget.</summary>
    private async Task<string?> PlaceProblemAsync(long? agentId, long? managerId, string? departmentId, decimal? budget)
    {
        var co = _current.CompanyId;
        if (budget is decimal b && b != -1 && (b < 0 || b > MaxDailyBudget)) return "Enter a daily budget between 0 and 100,000 USD.";
        if (!string.IsNullOrEmpty(departmentId) && !(await DepartmentNamesAsync()).ContainsKey(departmentId)) return "Pick one of your company's departments.";
        if (managerId is not long chosen || chosen <= 0) return null;
        if (chosen == agentId) return "An agent can't be its own manager.";
        var agents = await AgentRules.Agents(_db, co).AsNoTracking().Where(u => u.Status != AgentRules.Retired).Select(u => u.Id).ToListAsync();
        if (!agents.Contains(chosen))
            return await ResponsibleProblemAsync(chosen) == null ? null : "The manager must be an active person or an agent in your company.";
        var profiles = await _profiles.ForCompanyAsync(co);
        var owners = await _db.ServicePrincipals.AsNoTracking().Where(s => s.CompanyId == co).ToDictionaryAsync(s => s.UserId, s => s.OwnerUserId);
        var seen = new HashSet<long>();
        for (long? at = chosen; at is long current && agents.Contains(current) && seen.Add(current);
             at = profiles.GetValueOrDefault(current)?.ManagerId ?? owners.GetValueOrDefault(current))
            if (current == agentId) return "That would make a loop: this agent is already above that manager in the org chart.";
        return null;
    }

    [HttpPost("{id:long}/pause")]
    public Task<IActionResult> Pause(long id) => Update(id, new UpdatePayload(Status: "inactive"));

    [HttpPost("{id:long}/resume")]
    public Task<IActionResult> Resume(long id) => Update(id, new UpdatePayload(Status: "active"));

    /// <summary>Permanent: secrets are revoked, history stays, and its direct reports move to its manager.</summary>
    [HttpPost("{id:long}/retire")]
    public async Task<IActionResult> Retire(long id)
    {
        if (!CanEdit) return NoEdit();
        await WriteGate.WaitAsync();
        try
        {
            var user = await FindAsync(id);
            var sp = await _db.ServicePrincipals.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == id && x.CompanyId == _current.CompanyId);
            if (user == null || sp == null) return NotFound();
            if (user.Status == AgentRules.Retired) return Bad(IsRetired);
            if (await AboveYouAsync(user) is { } above) return above;
            user.Status = AgentRules.Retired;
            await _db.SaveChangesAsync();
            await _sp.RevokeAllAsync(id);
            ValuePulse.Backend.API.Configuration.CurrentPrincipalCache.Invalidate(id);
            var profiles = await _profiles.ForCompanyAsync(_current.CompanyId);
            var myManager = profiles.GetValueOrDefault(id)?.ManagerId ?? sp.OwnerUserId;
            foreach (var report in profiles.Values.Where(x => x.ManagerId == id))
            {
                report.ManagerId = myManager;
                await _profiles.SaveAsync(report);
                await AuditAsync(report.UserId, "agent.manager");
            }
            await AuditAsync(id, "agent.retire");
            return Ok(await DtoAsync(user));
        }
        finally { WriteGate.Release(); }
    }

    /// <summary>People and agents with who each reports to; retired agents are left out.</summary>
    [HttpGet("orgchart")]
    public async Task<IActionResult> OrgChart()
    {
        if (!CanView) return NoView();
        var co = _current.CompanyId;
        var agents = await AgentRules.Agents(_db, co).AsNoTracking().Where(u => u.Status != AgentRules.Retired).OrderBy(u => u.Name).ToListAsync();
        var profiles = await _profiles.ForCompanyAsync(co);
        var owners = await _db.ServicePrincipals.AsNoTracking().Where(s => s.CompanyId == co).ToDictionaryAsync(s => s.UserId, s => s.OwnerUserId);
        var departments = await DepartmentNamesAsync();
        var nodes = agents.Select(a =>
        {
            var profile = profiles.GetValueOrDefault(a.Id);
            return new OrgNode(a.Id.ToString(), a.Name, "agent", profile?.Title ?? "",
                profile?.DepartmentId is { } d ? departments.GetValueOrDefault(d) : null,
                (profile?.ManagerId ?? owners.GetValueOrDefault(a.Id))?.ToString(), a.Status == "active" ? "active" : "inactive");
        }).ToList();
        var above = nodes.Where(n => n.ManagerId != null).Select(n => long.Parse(n.ManagerId!)).Except(agents.Select(a => a.Id)).ToList();
        var people = await _db.Users.AsNoTracking().Where(u => u.CompanyId == co && u.Kind != "service" && u.Kind != "support" && above.Contains(u.Id))
            .OrderBy(u => u.Name).ToListAsync();
        nodes.AddRange(people.Select(u => new OrgNode(u.Id.ToString(), u.Name, "person", "", null, null, null)));
        return Ok(new { nodes });
    }

    [HttpPut("{id:long}/avatar")]
    public async Task<IActionResult> SetAvatar(long id, [FromBody] AvatarPayload? p)
    {
        if (!CanEdit) return NoEdit();
        var user = await FindAsync(id);
        if (user == null) return NotFound();
        if (await AboveYouAsync(user) is { } above) return above;
        if (await AvatarStore.SetAsync(_db, _blob, user, p?.Image, BlobContainer) is { } problem) return Bad(problem);
        await AuditAsync(id, "sp.avatar.set");
        return Ok(await DtoAsync(user));
    }

    [HttpDelete("{id:long}/avatar")]
    public async Task<IActionResult> RemoveAvatar(long id)
    {
        if (!CanEdit) return NoEdit();
        var user = await FindAsync(id);
        if (user == null) return NotFound();
        if (await AboveYouAsync(user) is { } above) return above;
        await AvatarStore.RemoveAsync(_db, _blob, user, BlobContainer);
        await AuditAsync(id, "sp.avatar.remove");
        return Ok(await DtoAsync(user));
    }

    /// <summary>A new secret (for rotation): shown once; the old one keeps working until you revoke it.</summary>
    [HttpPost("{id:long}/secrets")]
    public async Task<IActionResult> AddSecret(long id, [FromBody] SecretPayload? p)
    {
        if (!CanEdit) return NoEdit();
        var user = await FindAsync(id);
        if (user == null) return NotFound();
        if (user.Status == AgentRules.Retired) return Bad(IsRetired);
        if (await AboveYouAsync(user) is { } above) return above;
        var secret = await _sp.AddSecretAsync(id, _current.CompanyId, p?.Label, p?.Days ?? 180, _current.UserId);
        return Ok(new { secret = secret.Value, agent = await DtoAsync(user) });
    }

    [HttpDelete("{id:long}/secrets/{secretId:guid}")]
    public async Task<IActionResult> RevokeSecret(long id, Guid secretId)
    {
        if (!CanEdit) return NoEdit();
        var user = await FindAsync(id);
        if (user == null) return NotFound();
        if (await AboveYouAsync(user) is { } above) return above;
        return await _sp.RevokeSecretAsync(id, _current.CompanyId, secretId, _current.UserId) ? Ok(await DtoAsync(user)) : NotFound();
    }
}
