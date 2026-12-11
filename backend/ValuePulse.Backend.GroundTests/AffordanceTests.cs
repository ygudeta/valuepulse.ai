using System.Text.Json;
using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.Models.Graph.Semantic;
namespace GroundTests;
public class AffordanceTests
{
    [Fact]
    public void AirlineOntologyShowsSpecificVisuals()
    {
        var path = "/private/tmp/claude-501/-Users-yared-gudetavaluepulse-ai-Documents-valuepulse/9255de28-51ac-478a-be17-a5f7387afa24/scratchpad/ont.json";
        if (!File.Exists(path)) return;
        var k = new DashboardBusinessKnowledge { Ontology = JsonSerializer.Deserialize<BusinessOntology>(File.ReadAllText(path)) };
        var text = k.Affordances();
        File.WriteAllText(path + ".affordances.txt", text);
        Assert.Contains("PathMap", text);
        Assert.Contains("SeatMap", text);
        Assert.Contains("PointMap", text);
    }
}
