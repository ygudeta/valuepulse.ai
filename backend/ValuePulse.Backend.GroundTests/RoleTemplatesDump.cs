using ValuePulse.Backend.Models.API.Governance;
using Xunit;
namespace GroundTests;
public class RoleTemplatesDump
{
    [Fact]
    public void Dump()
    {
        var o = Environment.GetEnvironmentVariable("RT_OUT"); if (string.IsNullOrEmpty(o)) return;
        File.WriteAllText(o, Newtonsoft.Json.JsonConvert.SerializeObject(RoleTemplates.List()));
        File.WriteAllText(o + ".perm.json", Newtonsoft.Json.JsonConvert.SerializeObject(GovernancePermissionDictionary.CreateScopes()));
    }
}
