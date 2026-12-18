using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Collab;

/// <summary>
/// CollabIQ Org chart: the active members of the caller's company (people and AI agents) with only the fields the
/// chart needs. Read-only; no email, mailbox, permissions or role ids.
/// </summary>
public sealed class CollabOrgService
{
    private readonly AppDbContext _db;
    private readonly IAgentProfileStore? _profiles;
    private readonly ILogger<CollabOrgService>? _log;

    public CollabOrgService(AppDbContext db, IAgentProfileStore? profiles = null, ILogger<CollabOrgService>? log = null)
    {
        _db = db;
        _profiles = profiles;
        _log = log;
    }

    /// <summary>Agent profiles (where an agent's department is set). The chart still opens if that store is down.</summary>
    private async Task<Dictionary<long, AgentProfileDoc>> ProfilesAsync(long companyId)
    {
        if (_profiles == null) return new();
        try { return await _profiles.ForCompanyAsync(companyId); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log?.LogWarning(ex, "Org chart: agent profiles unavailable for company {CompanyId}", companyId);
            return new();
        }
    }

    public async Task<List<Dictionary<string, object?>>> OrgAsync(long companyId, CancellationToken ct)
    {
        var rows = await _db.Users.AsNoTracking()
            .Where(u => u.CompanyId == companyId && u.Status == "active" && u.Kind != "support")
            .Select(u => new
            {
                u.Id, u.Name, u.Kind, u.Image, u.DepartmentId, u.OwnerId,
                Role = u.Role != null ? u.Role.Name : null,
            }).ToListAsync(ct);

        // people, and service accounts that are AI agents (their name ends with "(AI agent)")
        var members = rows.Where(u => u.Kind != "service" || AgentRules.IsAgentName(u.Name)).ToList();
        var ids = members.Select(m => m.Id).ToHashSet();
        var agentIds = members.Where(m => m.Kind == "service").Select(m => m.Id).ToList();
        var agents = await _db.ServicePrincipals.AsNoTracking()
            .Where(p => p.CompanyId == companyId && agentIds.Contains(p.UserId))
            .Select(p => new { p.UserId, p.Description, p.OwnerUserId }).ToDictionaryAsync(p => p.UserId, ct);

        // a user's DepartmentId is an id into the company's department list: send the name, never the id
        var depts = (await _db.Companies.AsNoTracking().Where(c => c.Id == companyId).Select(c => c.Departments).FirstOrDefaultAsync(ct))
            ?.Where(d => d.Id != null).GroupBy(d => d.Id!).ToDictionary(g => g.Key, g => g.First().Name) ?? new Dictionary<string, string>();

        // an agent's department is set on its profile (Access management › Agents); the account's own one is the fallback
        var profiles = agentIds.Count == 0 ? new() : await ProfilesAsync(companyId);
        string? DepartmentOf(long id, bool agent, string? accountDepartment)
        {
            var d = (agent ? profiles.GetValueOrDefault(id)?.DepartmentId : null) ?? accountDepartment;
            return d == null ? null : depts.GetValueOrDefault(d);
        }

        // who a member reports to: people their owner (Users.OwnerId), AI agents the person accountable for them
        // (ServicePrincipal.OwnerUserId). Only an active member of this company, never oneself.
        long? OwnerOf(long id, bool agent, long? userOwner)
        {
            var o = agent ? agents.GetValueOrDefault(id)?.OwnerUserId : userOwner;
            return o is long v && v != id && ids.Contains(v) ? v : null;
        }
        var reportCounts = members.Select(m => OwnerOf(m.Id, m.Kind == "service", m.OwnerId))
            .Where(o => o != null).GroupBy(o => o!.Value).ToDictionary(g => g.Key, g => g.Count());

        return members.OrderBy(m => m.Name).Select(m =>
        {
            var isAgent = m.Kind == "service";
            var owner = OwnerOf(m.Id, isAgent, m.OwnerId);
            var item = new Dictionary<string, object?>
            {
                ["id"] = m.Id,
                ["name"] = m.Name,
                ["kind"] = isAgent ? "agent" : "person",
                ["roleName"] = m.Role,
                ["department"] = DepartmentOf(m.Id, isAgent, m.DepartmentId),
                ["picture"] = m.Image,
                // only an active member of this company; never oneself
                ["reportsTo"] = owner,
                ["directReports"] = reportCounts.GetValueOrDefault(m.Id),
            };
            if (isAgent) item["description"] = agents.GetValueOrDefault(m.Id)?.Description ?? "";
            return item;
        }).ToList();
    }
}
