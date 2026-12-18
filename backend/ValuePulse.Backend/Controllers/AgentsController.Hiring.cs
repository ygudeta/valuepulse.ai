using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Settings;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>Hiring from the role catalog, team agent roles, company limits, skill profiles and the agent's own view.</summary>
public sealed partial class AgentsController
{
    /// <summary>What a team's agent role gets when it doesn't exist yet: its own documents and team chat, nothing to administer.</summary>
    internal static Dictionary<string, List<string>> LeastPrivilege() => new()
    {
        ["workiq"] = new() { "workiqAccess", "workiqFileCreate", "workiqFileShare" },
        ["collabiq"] = new() { "collabAccess" },
    };

    /// <summary>The company's "Agent · &lt;team&gt;" role, created on first use. An existing one is never widened.</summary>
    private async Task<(long RoleId, string? Problem)> TeamRoleAsync(string team, bool create)
    {
        var name = AgentRules.RolePrefix + team.Trim();
        var lower = name.ToLower();
        var role = await _db.Roles.FirstOrDefaultAsync(r => r.CompanyId == _current.CompanyId && r.Name.ToLower() == lower);
        if (role != null) return (role.Id, await RoleProblemAsync(role.Id));
        var missing = DirectoryGuard.Missing(User, LeastPrivilege());
        if (missing.Count > 0) return (0, $"You can't give an agent permissions you don't have yourself ({string.Join(", ", missing)}).");
        if (!create) return (0, null);
        role = new RoleDB { CompanyId = _current.CompanyId, Name = name, Status = "active", Note = "Created when the first agent of this team was hired.", Scopes = LeastPrivilege() };
        _db.Roles.Add(role);
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(_current.CompanyId, "Role", role.Id.ToString(), _current.UserId, "role.create", true, "service", detail: name, collapse: false);
        return (role.Id, null);
    }

    private async Task<CompanyAgentLimits> LimitsAsync() =>
        _hiring == null ? CompanyAgentLimits.None : await _hiring.LimitsAsync(_current.CompanyId);

    private Task<int> CountedAgentsAsync() => AgentRules.Agents(_db, _current.CompanyId).CountAsync(u => u.Status != AgentRules.Retired);

    private async Task<string?> AgentLimitProblemAsync() =>
        (await LimitsAsync()).AgentLimit is int limit && await CountedAgentsAsync() >= limit
            ? $"Your company's agent limit of {limit} is reached. Retire an agent, or ask your provider to raise the limit." : null;

    private async Task<CatalogRole?> CatalogRoleAsync(string key) =>
        AgentCatalog.BuiltIn.FirstOrDefault(r => r.Key == key)
        ?? (_hiring == null ? null : (await _hiring.RolesAsync(_current.CompanyId)).FirstOrDefault(r => r.Key == key));

    private static string? SkillsProblem(AgentSkillProfile? s)
    {
        if (s == null) return null;
        if (s.Skills == null || s.Limits == null || s.Expertise == null) return "Send the whole skill profile.";
        if (!AgentCatalog.Seniorities.Contains(s.Seniority)) return "Pick a seniority from the list.";
        if (s.Skills.Any(k => string.IsNullOrWhiteSpace(k.Name) || !AgentCatalog.Levels.Contains(k.Level))) return "Every skill needs a name and a level: Working, Strong or Expert.";
        return System.Text.Json.JsonSerializer.Serialize(s).Length > 40_000 ? "Keep the skill profile under 40,000 characters." : null;
    }

    [HttpGet("{id:long}/skills")]
    public async Task<IActionResult> Skills(long id)
    {
        if (!CanView) return NoView();
        if (await FindAsync(id) == null) return NotFound();
        return Ok((await _profiles.ForCompanyAsync(_current.CompanyId)).GetValueOrDefault(id)?.Skills ?? new AgentSkillProfile());
    }

    [HttpPut("{id:long}/skills")]
    public async Task<IActionResult> SetSkills(long id, [FromBody] AgentSkillProfile skills)
    {
        if (!CanEdit) return NoEdit();
        var user = await FindAsync(id);
        if (user == null) return NotFound();
        if (user.Status == AgentRules.Retired) return Bad(IsRetired);
        if (await AboveYouAsync(user) is { } above) return above;
        if (SkillsProblem(skills) is { } invalid) return Bad(invalid);
        await WriteGate.WaitAsync();
        try
        {
            var profile = (await _profiles.ForCompanyAsync(_current.CompanyId)).GetValueOrDefault(id)
                ?? new AgentProfileDoc { UserId = id, CompanyId = _current.CompanyId };
            profile.Skills = skills;
            await _profiles.SaveAsync(profile);
        }
        finally { WriteGate.Release(); }
        await AuditAsync(id, "agent.skills");
        return Ok(skills);
    }

    /// <summary>The signed-in agent reads its own profile and what is left of today's budget. Read only.</summary>
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = await FindAsync(_current.UserId);
        if (user == null) return StatusCode(403, new { message = "Only an agent has this page." });
        var profile = (await _profiles.ForCompanyAsync(_current.CompanyId)).GetValueOrDefault(user.Id);
        var used = (await _spend.ForAsync(_current.CompanyId, new[] { user.Id })).GetValueOrDefault(user.Id)?.Today ?? 0;
        return Ok(new
        {
            id = user.Id.ToString(), name = user.Name, title = profile?.Title ?? "", responsibilities = profile?.Responsibilities ?? "",
            skills = profile?.Skills, charter = profile?.Charter, model = profile?.Model, triggers = profile?.Triggers ?? new(),
            dailyBudgetUsd = profile?.DailyBudgetUsd,
            budgetLeftUsd = profile?.DailyBudgetUsd is decimal b ? Math.Max(0, b - used) : (decimal?)null,
        });
    }
}
