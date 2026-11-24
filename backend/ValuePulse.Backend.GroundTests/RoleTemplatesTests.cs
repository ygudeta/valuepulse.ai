using ValuePulse.Backend.Models.API.Governance;
using Xunit;

namespace GroundTests;

public class RoleTemplatesTests
{
    [Fact]
    public void Every_template_permission_exists_in_the_catalog()
    {
        var catalog = GovernancePermissionDictionary.AsScopePermissionLookup();
        foreach (var t in RoleTemplates.List())
            foreach (var (scope, perms) in t.Scopes)
            {
                Assert.True(catalog.ContainsKey(scope), $"{t.Key}: unknown scope {scope}");
                foreach (var p in perms) Assert.True(catalog[scope].ContainsKey(p), $"{t.Key}: unknown permission {scope}:{p}");
            }
    }

    [Fact]
    public void Technical_flag_follows_the_permissions()
    {
        foreach (var t in RoleTemplates.List())
        {
            var access = RoleTemplates.AccessFor(t.Scopes.ToDictionary(k => k.Key, v => v.Value.ToList()));
            Assert.Equal(t.Technical, access.Technical);
        }
        Assert.False(RoleTemplates.List().Single(t => t.Key == "business").Scopes.ContainsKey("repositories"));
        Assert.Equal(new[] { "Tables" }, RoleTemplates.AccessFor(new Dictionary<string, List<string>> { ["repositories"] = new() { "repositoryDetailsRead" }, ["products"] = new() { "productsList" } }).Areas);
        Assert.False(RoleTemplates.AccessFor(new Dictionary<string, List<string>> { ["repositories"] = new() }).Technical);
    }
}
