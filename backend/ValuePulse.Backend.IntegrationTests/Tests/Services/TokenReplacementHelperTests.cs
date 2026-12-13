using ValuePulse.Backend.Services;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Pure unit tests for <see cref="TokenReplacementHelper"/>.
/// No external dependencies – runs offline.
/// </summary>
public class TokenReplacementHelperTests
{
    // ── Basic hydration ─────────────────────────────────────────────────────

    [Fact]
    public void HydrateTokens_WithActiveFilter_ReplacesTokensCorrectly()
    {
        const string template =
            "SELECT * FROM t WHERE ({{CHANNEL_ACTIVE}} = 0 OR channel IN ({{CHANNEL_VALUES}}))";

        var filters = new Dictionary<string, List<string>>
        {
            ["CHANNEL"] = new() { "Email", "Social" }
        };

        var result = TokenReplacementHelper.HydrateTokens(template, filters);

        // ACTIVE token should be replaced with 1 (filter is active)
        bool hasActive = result.Contains("1") || result.Contains("= 1");
        hasActive.Should().BeTrue("ACTIVE token should be replaced with 1 when filter has values");
        result.Should().Contain("'Email'");
        result.Should().Contain("'Social'");
    }

    [Fact]
    public void HydrateTokens_InactiveFilter_ReplacesActiveWith0()
    {
        const string template =
            "SELECT * FROM t WHERE ({{STATUS_ACTIVE}} = 0 OR status IN ({{STATUS_VALUES}}))";

        var result = TokenReplacementHelper.HydrateTokens(template, new());

        result.Should().Contain("0", "ACTIVE token should be 0 when no filter values");
        result.Should().NotContain("{{STATUS_ACTIVE}}");
        result.Should().NotContain("{{STATUS_VALUES}}");
    }

    [Fact]
    public void HydrateTokens_AllValue_TreatedAsInactive()
    {
        const string template =
            "SELECT * FROM t WHERE ({{REGION_ACTIVE}} = 0 OR region IN ({{REGION_VALUES}}))";

        var filters = new Dictionary<string, List<string>>
        {
            ["REGION"] = new() { "All" }
        };

        var result = TokenReplacementHelper.HydrateTokens(template, filters);

        result.Should().Contain("0");
        result.Should().NotContain("'All'", "\"All\" should not be injected as a literal value");
    }

    [Fact]
    public void HydrateTokens_NullFilters_TreatsAllAsInactive()
    {
        const string template =
            "SELECT 1 WHERE ({{X_ACTIVE}} = 1 AND col IN ({{X_VALUES}}))";

        var result = TokenReplacementHelper.HydrateTokens(template, null!);

        result.Should().NotContain("{{X_ACTIVE}}");
        result.Should().NotContain("{{X_VALUES}}");
        result.Should().Contain("0");
    }

    [Fact]
    public void HydrateTokens_SqlInjectionAttempt_EscapesSingleQuote()
    {
        const string template =
            "WHERE ({{NAME_ACTIVE}} = 0 OR name IN ({{NAME_VALUES}}))";

        var filters = new Dictionary<string, List<string>>
        {
            ["NAME"] = new() { "O'Reilly" }
        };

        var result = TokenReplacementHelper.HydrateTokens(template, filters);

        result.Should().Contain("O''Reilly", "single quotes must be escaped to prevent SQL injection");
        result.Should().NotContain("O'Reilly", "unescaped single quote should not appear");
    }

    [Fact]
    public void HydrateTokens_MultipleFilters_AllReplaced()
    {
        const string template =
            "WHERE ({{A_ACTIVE}} = 0 OR a IN ({{A_VALUES}})) " +
            "AND ({{B_ACTIVE}} = 0 OR b IN ({{B_VALUES}}))";

        var filters = new Dictionary<string, List<string>>
        {
            ["A"] = new() { "x" },
            ["B"] = new() { "y", "z" }
        };

        var result = TokenReplacementHelper.HydrateTokens(template, filters);

        result.Should().NotContain("{{");
        result.Should().Contain("'x'");
        result.Should().Contain("'y'");
        result.Should().Contain("'z'");
    }

    [Fact]
    public void HydrateTokens_NullOrEmptyTemplate_ReturnsUnchanged()
    {
        TokenReplacementHelper.HydrateTokens(null!, new()).Should().BeNull();
        TokenReplacementHelper.HydrateTokens("", new()).Should().Be("");
        TokenReplacementHelper.HydrateTokens("   ", new()).Should().Be("   ");
    }

    [Fact]
    public void HydrateTokens_ActiveOnly_ReplacesActiveLeavesSqlValid()
    {
        // ACTIVE without _VALUES (e.g. "... = 0 OR TRUE") — hydrate ACTIVE only
        const string template = "WHERE ({{THREAT_ACTIVE}} = 0 OR TRUE) AND x = 1";

        var result = TokenReplacementHelper.HydrateTokens(template, new());

        result.Should().NotContain("{{THREAT_ACTIVE}}");
        result.Should().Contain("0 OR TRUE");
    }

    [Fact]
    public void HydrateTokens_ActiveOnly_WithFilter_ReplacesWith1()
    {
        const string template = "WHERE ({{THREAT_ACTIVE}} = 0 OR TRUE)";

        var filters = new Dictionary<string, List<string>> { ["THREAT"] = new() { "Open" } };

        var result = TokenReplacementHelper.HydrateTokens(template, filters);

        result.Should().Contain("(1 = 0 OR TRUE)");
        result.Should().NotContain("{{THREAT_ACTIVE}}");
    }

    [Fact]
    public void HydrateTokens_MixedFullPairsAndActiveOnly_ReplacesAll()
    {
        const string template =
            "WHERE ({{SEV_ACTIVE}} = 0 OR sev IN ({{SEV_VALUES}})) AND ({{THREAT_ACTIVE}} = 0 OR TRUE)";

        var filters = new Dictionary<string, List<string>> { ["SEV"] = new() { "Critical" } };

        var result = TokenReplacementHelper.HydrateTokens(template, filters);

        result.Should().Contain("'Critical'");
        result.Should().Contain("0 OR TRUE"); // THREAT inactive: (0 = 0 OR TRUE)
        result.Should().NotContain("{{");
    }
}
