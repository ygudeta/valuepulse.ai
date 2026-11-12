using FluentAssertions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Pure unit tests for time-bound data product access. No external dependencies.</summary>
public class DataProductAccessPolicyTests
{
    private static ResourceGrantDb Grant(DateTime? expiry, string status = "active") => new() { Expiry = expiry, Status = status };

    [Fact]
    public void ExpiredOrDisabledGrantsStopGivingAccess()
    {
        var now = DateTime.UtcNow;
        ResourceAccessEvaluator.IsLive(Grant(null), now).Should().BeTrue();
        ResourceAccessEvaluator.IsLive(Grant(now.AddDays(3)), now).Should().BeTrue();
        ResourceAccessEvaluator.IsLive(Grant(now.AddMinutes(-1)), now).Should().BeFalse();
        ResourceAccessEvaluator.IsLive(Grant(null, "disabled"), now).Should().BeFalse();
    }

    [Theory]
    [InlineData(new[] { "productDetailsRead", "productAIChat", "productQuery" }, false)]
    [InlineData(new[] { "productDetailsRead", "productUpdate" }, true)]
    [InlineData(new[] { "productPermissionCreate" }, true)]
    [InlineData(new[] { "productCertify" }, true)]
    public void ReadOnlyVersusElevated(string[] keys, bool elevated) =>
        TimeBoundAccessPolicy.IsElevated(keys).Should().Be(elevated);

    [Theory]
    [InlineData(new[] { "connectionDetailsRead", "connectionRepositoryRead", "connectionQuery", "connectionAIChat" }, false)]
    [InlineData(new[] { "connectionDetailsRead", "connectionUpdate" }, true)]
    [InlineData(new[] { "connectionPermissionCreate" }, true)]
    public void ConnectionReadOnlyVersusElevated(string[] keys, bool elevated) =>
        TimeBoundAccessPolicy.IsElevated("connection", keys).Should().Be(elevated);

    [Fact]
    public void ConnectionsAreStricterForElevatedAccess()
    {
        var o = new TimeBoundAccessPolicy(null!, null!, Microsoft.Extensions.Options.Options.Create(new AccessPolicyOptions()));
        o.For("connection").MaxElevatedDays.Should().Be(7);
        o.For("product").MaxElevatedDays.Should().Be(14);
        TimeBoundAccessPolicy.IsTimeBound("workflow").Should().BeFalse();
    }
}
