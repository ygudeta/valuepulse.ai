using ValuePulse.Backend.API.Services.DecisionIq;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>A39: Save as scenario / Try this never make a copy more visible than its source.</summary>
public class DecisionIqCopyAccessTests
{
    [Fact]
    public void A_restricted_scenarios_copy_stays_restricted_and_only_its_creator_owns_it()
    {
        var (access, level) = ScenarioAccess.ForCopy(new DecisionScenarioDoc { Access = "restricted", CreatedById = 1 });
        Assert.Equal("restricted", access);
        var copy = new DecisionScenarioDoc { Access = access, GeneralLevel = level, CreatedById = 2 };
        Assert.Null(ScenarioAccess.LevelOf(copy, 3, manager: false)); // another product viewer sees nothing
        Assert.Equal(ScenarioAccess.Owner, ScenarioAccess.LevelOf(copy, 2, manager: false));
    }

    [Fact]
    public void A_product_wide_scenarios_copy_is_view_only_for_others()
    {
        var (access, level) = ScenarioAccess.ForCopy(new DecisionScenarioDoc { Access = "product", GeneralLevel = ScenarioAccess.Run });
        Assert.Equal("product", access);
        Assert.Equal(ScenarioAccess.View, level);
    }
}
