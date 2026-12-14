using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.API.Services.Approvals;

/// <summary>
/// Gives "Approve agent requests" to the company admin roles of companies that existed before the permission did.
/// Only for a company where no role has any approval permission yet, so once an admin has set them up they are left alone
/// (saving a role drops an area with nothing ticked, so a per-role check would undo an admin who removed it).
/// </summary>
public static class ApprovalPermissionBackfill
{
    /// <returns>How many roles were changed (the caller saves).</returns>
    public static int Apply(IEnumerable<RoleDB> roles)
    {
        var changed = 0;
        foreach (var company in roles.GroupBy(r => r.CompanyId))
        {
            if (company.Any(r => r.Scopes?.ContainsKey("approvals") == true)) continue;
            foreach (var role in company)
            {
                if (role.Scopes == null || !(role.Scopes.TryGetValue("company", out var c) && c.Contains("companyUpdate"))) continue;
                role.Scopes = new Dictionary<string, List<string>>(role.Scopes) { ["approvals"] = new() { "decide" } };
                changed++;
            }
        }
        return changed;
    }
}
