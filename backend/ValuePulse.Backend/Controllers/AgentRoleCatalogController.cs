using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Shared;

namespace ValuePulse.Backend.API.Controllers;

/// <summary>The role catalog: built-in entries (read only) and the company's own.</summary>
[ApiController]
[Route("access/agent-roles-catalog")]
public sealed class AgentRoleCatalogController : ControllerBase
{
    private readonly IAgentHiringStore _store;
    private readonly ICurrentUserContext _current;
    private readonly AccessEventLog _audit;
    private readonly ValuePulse.Backend.Repository.AppDbContext _db;

    public AgentRoleCatalogController(IAgentHiringStore store, ICurrentUserContext current, AccessEventLog audit, ValuePulse.Backend.Repository.AppDbContext db)
    {
        _store = store;
        _current = current;
        _audit = audit;
        _db = db;
    }

    private bool CanView => DirectoryGuard.Has(User, "users", "usersList") || DirectoryGuard.Has(User, "roles", "rolesList");
    private bool CanEdit => DirectoryGuard.Has(User, "roles", "roleUpdate")
        && !_db.Users.Any(u => u.Id == _current.UserId && u.Kind == "service");
    private IActionResult No() => StatusCode(403, new { message = "You don't have access to the role catalog." });

    [HttpGet]
    public async Task<IActionResult> List()
    {
        if (!CanView) return No();
        var own = await _store.RolesAsync(_current.CompanyId);
        var all = AgentCatalog.BuiltIn.Concat(own.OrderBy(r => r.Title)).ToList();
        // what each team's agent role permits, in the words of the Roles screen, for the Access step of hiring
        var labels = ValuePulse.Backend.Models.API.Governance.GovernancePermissionDictionary.CreateScopes().ToDictionary(s => s.Key);
        var roles = await _db.Roles.AsNoTracking().Where(r => r.CompanyId == _current.CompanyId).ToListAsync();
        var teams = all.Select(r => r.Team).Concat(roles.Where(r => AgentRules.IsAgentRole(r.Name)).Select(r => r.Name[AgentRules.RolePrefix.Length..]))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order().Select(team =>
            {
                var role = roles.FirstOrDefault(r => string.Equals(r.Name, AgentRules.RolePrefix + team, StringComparison.OrdinalIgnoreCase));
                var scopes = role?.Scopes ?? AgentsController.LeastPrivilege();
                return new
                {
                    team,
                    exists = role != null,
                    permissions = scopes.Where(kv => labels.ContainsKey(kv.Key)).Select(kv =>
                        $"{labels[kv.Key].Label}: {string.Join(", ", labels[kv.Key].Permissions.Where(p => kv.Value.Contains(p.Key)).Select(p => p.Label))}"),
                };
            }).ToList();
        return Ok(new { roles = all, canEdit = CanEdit, teams });
    }

    private static string? Problem(CatalogRole r)
    {
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Length > 80 || r.Title.Contains('·')) return "Enter a title (up to 80 characters), without \"·\".";
        if (string.IsNullOrWhiteSpace(r.Department) || string.IsNullOrWhiteSpace(r.Team) || r.Department.Length > 60 || r.Team.Length > 40) return "A role needs a department and a team.";
        if (r.DailyBudgetUsd is < 0 or > 100_000) return "Enter a daily budget between 0 and 100,000 USD.";
        if (r.Skills?.Skills == null || r.Skills.Skills.Any(s => string.IsNullOrWhiteSpace(s.Name) || !AgentCatalog.Levels.Contains(s.Level))
            || !AgentCatalog.Seniorities.Contains(r.Skills.Seniority)) return "Every skill needs a name and a level, and the role a seniority from the list.";
        return System.Text.Json.JsonSerializer.Serialize(r).Length > 60_000 ? "Keep the role under 60,000 characters." : null;
    }

    private async Task<IActionResult> SaveAsync(CatalogRole role, string action)
    {
        role.BuiltIn = false;
        await _store.SaveRoleAsync(_current.CompanyId, role);
        await _audit.WriteAsync(_current.CompanyId, "AgentRoleCatalog", role.Key, _current.UserId, action, true, "service", detail: role.Title, collapse: false);
        return Ok(role);
    }

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] CatalogRole role)
    {
        if (!CanEdit) return No();
        if (Problem(role) is { } why) return BadRequest(new { message = why });
        role.Key = AgentCatalog.KeyOf(role.Title);
        if (role.Key.Length == 0) return BadRequest(new { message = "Use letters or digits in the title." });
        if (AgentCatalog.BuiltIn.Any(r => r.Key == role.Key) || (await _store.RolesAsync(_current.CompanyId)).Any(r => r.Key == role.Key))
            return Conflict(new { message = "A role with that title already exists." });
        return await SaveAsync(role, "agentrole.create");
    }

    [HttpPut("{key}")]
    public async Task<IActionResult> Change(string key, [FromBody] CatalogRole role)
    {
        if (!CanEdit) return No();
        if (AgentCatalog.BuiltIn.Any(r => r.Key == key)) return BadRequest(new { message = "Built-in roles can't be edited. Copy it instead." });
        if (!(await _store.RolesAsync(_current.CompanyId)).Any(r => r.Key == key)) return NotFound();
        if (Problem(role) is { } why) return BadRequest(new { message = why });
        role.Key = key;
        return await SaveAsync(role, "agentrole.update");
    }

    [HttpDelete("{key}")]
    public async Task<IActionResult> Remove(string key)
    {
        if (!CanEdit) return No();
        if (AgentCatalog.BuiltIn.Any(r => r.Key == key)) return BadRequest(new { message = "Built-in roles can't be removed." });
        if (!(await _store.RolesAsync(_current.CompanyId)).Any(r => r.Key == key)) return NotFound();
        await _store.DeleteRoleAsync(_current.CompanyId, key);
        await _audit.WriteAsync(_current.CompanyId, "AgentRoleCatalog", key, _current.UserId, "agentrole.delete", true, "service", collapse: false);
        return NoContent();
    }
}
