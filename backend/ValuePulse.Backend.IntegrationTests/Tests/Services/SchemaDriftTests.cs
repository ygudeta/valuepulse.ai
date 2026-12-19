using FluentAssertions;
using ValuePulse.Backend.API.Services.SchemaDrift;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class SchemaDriftTests
{
    private static SchemaColumn C(string n, string t) => new(n, t, "YES");

    [Fact]
    public void Added_column_is_safe_removed_is_breaking()
    {
        var d = SchemaDiff.Diff(new[] { C("id", "integer"), C("old", "text") }, new[] { C("id", "integer"), C("fresh", "text") });
        d.Should().BeEquivalentTo(new[]
        {
            new SchemaChange("added", "fresh", null, "text", false),
            new SchemaChange("removed", "old", "text", null, true),
        });
    }

    [Theory]
    [InlineData("integer", "bigint", false)]
    [InlineData("smallint", "integer", false)]
    [InlineData("integer", "numeric", false)]
    [InlineData("real", "double precision", false)]
    [InlineData("character varying", "text", false)]
    [InlineData("bigint", "integer", true)]
    [InlineData("text", "integer", true)]
    [InlineData("numeric", "integer", true)]
    public void Retype_is_breaking_unless_it_widens(string from, string to, bool breaking)
    {
        var d = SchemaDiff.Diff(new[] { C("a", from) }, new[] { C("a", to) });
        d.Should().ContainSingle().Which.Should().Be(new SchemaChange("retyped", "a", from, to, breaking));
    }

    [Fact]
    public void Same_columns_in_other_case_or_order_are_no_change()
    {
        SchemaDiff.Diff(new[] { C("Id", "int4"), C("Name", "text") }, new[] { C("name", "text"), C("id", "integer") }).Should().BeEmpty();
    }

    [Fact]
    public void Three_differences_are_listed_exactly()
    {
        var before = new[] { C("id", "integer"), C("amount", "integer"), C("note", "text") };
        var after = new[] { C("id", "integer"), C("amount", "text"), C("region", "text") };
        var d = SchemaDiff.Diff(before, after);
        d.Select(x => (x.Kind, x.Column, x.Breaking)).Should().BeEquivalentTo(new[] { ("added", "region", false), ("retyped", "amount", true), ("removed", "note", true) });
    }

    [Fact]
    public void A_failed_refresh_is_never_a_mass_deletion()
    {
        SchemaDiff.Judge(20, 0, true, "connection refused").Status.Should().Be("failed");
        SchemaDiff.Judge(20, 0, false, null).Status.Should().Be("failed"); // empty result
        SchemaDiff.Judge(20, 4, false, null).Status.Should().Be("suspect"); // most tables missing
        SchemaDiff.Judge(20, 19, false, null).Status.Should().Be("ok");
        SchemaDiff.Judge(2, 1, false, null).Status.Should().Be("ok"); // too few known to call it partial
    }

    [Fact]
    public void Column_names_match_as_whole_words_only()
    {
        SchemaImpactService.Mentions("SELECT SUM(amount) FROM t", "amount").Should().BeTrue();
        SchemaImpactService.Mentions("SELECT \"Amount\" FROM t", "amount").Should().BeTrue();
        SchemaImpactService.Mentions("SELECT amount_total FROM t", "amount").Should().BeFalse();
        SchemaImpactService.Mentions("SELECT prior_amount FROM t", "amount").Should().BeFalse();
        SchemaImpactService.Mentions(null, "amount").Should().BeFalse();
    }

    [Fact]
    public void First_mentioned_column_is_reported()
    {
        SchemaImpactService.FirstMentioned(new string?[] { "SUM(qty)", null }, new[] { "amount", "qty" }).Should().Be("qty");
        SchemaImpactService.FirstMentioned(new string?[] { "SUM(qty)" }, new[] { "amount" }).Should().BeNull();
    }
}
