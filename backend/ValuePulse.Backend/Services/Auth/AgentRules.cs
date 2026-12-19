using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>
/// What makes an account an AI agent, and the least privilege that goes with it. An agent is a service account whose
/// name ends "(AI agent)". It holds an agent role ("Agent · …"), never administers access, and whatever its role or
/// extras say, those permissions are left out of its tokens.
/// </summary>
public static class AgentRules
{
    public const string Suffix = "(AI agent)";
    public const string RolePrefix = "Agent · ";
    public const string NameSeparator = " · ";

    /// <summary>
    /// Who may see agents (Access Management → Agents: the list, an agent's page and its Tools panel): people who can
    /// list users or roles. Changing agents needs more (AgentsController.CanEdit).
    /// </summary>
    public static bool CanViewAgents(System.Security.Claims.ClaimsPrincipal user) =>
        ValuePulse.Backend.API.Services.ResourceGrants.DirectoryGuard.Has(user, "users", "usersList")
        || ValuePulse.Backend.API.Services.ResourceGrants.DirectoryGuard.Has(user, "roles", "rolesList");

    public static bool IsAgentName(string? name) => name != null && name.TrimEnd().EndsWith(Suffix, StringComparison.OrdinalIgnoreCase);
    public static bool IsAgent(UserDB user) => string.Equals(user.Kind, "service", StringComparison.OrdinalIgnoreCase) && IsAgentName(user.Name);
    public static bool IsAgentRole(string? roleName) => roleName != null && roleName.StartsWith(RolePrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Administration, user management and role management.</summary>
    public static bool IsForbidden(string scope, string permission) =>
        scope is "users" or "roles" || (scope == "company" && permission == "companyUpdate")
        || (scope == "sandboxes" && permission == "sandboxManage");

    public static List<string> Forbidden(IDictionary<string, List<string>>? scopes) =>
        (scopes ?? new Dictionary<string, List<string>>())
        .SelectMany(kv => (kv.Value ?? new()).Where(p => IsForbidden(kv.Key, p)).Select(p => $"{kv.Key}:{p}"))
        .ToList();

    /// <summary>"Nova · Release Notes Writer (AI agent)" → ("Nova", "Release Notes Writer").</summary>
    public static (string ShortName, string Title) Split(string name)
    {
        var bare = name.Trim();
        if (IsAgentName(bare)) bare = bare[..^Suffix.Length].TrimEnd();
        var at = bare.IndexOf(NameSeparator, StringComparison.Ordinal);
        return at < 0 ? (bare, "") : (bare[..at].Trim(), bare[(at + NameSeparator.Length)..].Trim());
    }

    public static string Compose(string shortName, string title) =>
        title.Length == 0 ? $"{shortName} {Suffix}" : $"{shortName}{NameSeparator}{title} {Suffix}";

    /// <summary>Account statuses beyond "active" and "inactive" (paused). Neither gets or uses a token.</summary>
    public const string Retired = "retired", OwnerInactive = "owner_inactive";

    /// <summary>An agent only works while an active person of its company answers for it.</summary>
    public static async Task<bool> LacksResponsibleAsync(AppDbContext db, UserDB user)
    {
        if (!IsAgent(user)) return false;
        var owner = await db.ServicePrincipals.AsNoTracking().Where(p => p.UserId == user.Id).Select(p => p.OwnerUserId).FirstOrDefaultAsync();
        return owner == null || !await db.Users.AsNoTracking().AnyAsync(u => u.Id == owner && u.CompanyId == user.CompanyId && u.Status == "active");
    }

    public static IQueryable<UserDB> Agents(AppDbContext db, long companyId)
    {
        var suffix = Suffix.ToLower();
        return db.Users.Where(u => u.CompanyId == companyId && u.Kind == "service" && u.Status != "deleted" && u.Name.ToLower().EndsWith(suffix));
    }
}
