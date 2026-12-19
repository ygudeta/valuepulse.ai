using System.Text.Json;
using FluentAssertions;
using ValuePulse.Backend.API.Controllers;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The last-run summary on the source page reads area, reason and fix; stored skips are PascalCase.</summary>
public class SourceCatalogStoredSkipsTests
{
    [Fact]
    public void Stored_skips_come_back_with_camelCase_keys()
    {
        var stored = JsonSerializer.Serialize(new[] { new { Area = "Tags on columns", Reason = "Missing privilege: SELECT", Fix = "Grant USE CATALOG" } });
        var skips = SourceCatalogController.ParseSkips(stored);
        skips.Should().ContainSingle();
        skips[0]["area"].Should().Be("Tags on columns");
        skips[0]["reason"].Should().Be("Missing privilege: SELECT");
        skips[0]["fix"].Should().Be("Grant USE CATALOG");
        skips[0].Should().NotContainKey("Area");
    }

    [Fact]
    public void Empty_or_missing_json_gives_no_skips()
    {
        SourceCatalogController.ParseSkips("").Should().BeEmpty();
        SourceCatalogController.ParseSkips("[]").Should().BeEmpty();
    }
}
