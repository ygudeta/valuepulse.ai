using FluentAssertions;
using ValuePulse.Backend.API.Services.SchemaDrift;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Schema change rules after review: text widening, what-if shares the real-change decision, drops need evidence, plain errors.</summary>
public class SchemaDriftRulesTests
{
    private static SchemaColumn C(string n, string t) => new(n, t, "YES");

    [Theory]
    [InlineData("text", "character varying", true)]       // an unbounded varchar holds any text
    [InlineData("text", "varchar", true)]
    [InlineData("text", "character varying(50)", false)]  // can cut values
    [InlineData("text", "varchar(255)", false)]
    [InlineData("text", "character(10)", false)]
    [InlineData("character varying(50)", "character varying(100)", true)]
    [InlineData("varchar(100)", "varchar(50)", false)]
    [InlineData("varchar(50)", "text", true)]
    [InlineData("character varying", "text", true)]
    [InlineData("char(3)", "text", true)]
    [InlineData("varchar(10)", "char(10)", false)]
    [InlineData("integer", "bigint", true)]
    [InlineData("bigint", "integer", false)]
    public void Text_retypes_are_safe_only_when_they_widen(string from, string to, bool widening) =>
        SchemaDiff.IsWidening(from, to).Should().Be(widening);

    [Fact]
    public void Text_to_bounded_varchar_is_labelled_breaking_and_to_unbounded_is_safe()
    {
        SchemaDiff.Diff(new[] { C("a", "text") }, new[] { C("a", "character varying(40)") }).Should().ContainSingle().Which.Breaking.Should().BeTrue();
        SchemaDiff.Diff(new[] { C("a", "text") }, new[] { C("a", "character varying") }).Should().ContainSingle().Which.Breaking.Should().BeFalse();
        SchemaDiff.Diff(new[] { C("a", "varchar") }, new[] { C("a", "character varying") }).Should().BeEmpty("the same type spelled two ways");
    }

    [Fact]
    public void What_if_is_judged_with_the_same_rules_as_a_real_change()
    {
        var cols = new[] { C("id", "integer"), C("amount", "integer") };
        SchemaDiff.Proposed(cols, "remove", "Amount", null).Should().BeEquivalentTo(new[] { new SchemaChange("removed", "amount", "integer", null, true) });
        SchemaDiff.Proposed(cols, "retype", "amount", "bigint").Should().BeEquivalentTo(new[] { new SchemaChange("retyped", "amount", "integer", "bigint", false) });
        SchemaDiff.Proposed(cols, "retype", "amount", "text")!.Single().Breaking.Should().BeTrue();
        SchemaDiff.Proposed(cols, "retype", "amount", null)!.Single().Breaking.Should().BeTrue("no new type given");
        SchemaDiff.Proposed(cols, "rename", "amount", null, "total")!.Where(x => x.Breaking).Select(x => x.Column).Should().Equal("amount");
        SchemaDiff.Proposed(cols, "remove", "amonut", null).Should().BeNull("not a column of the table");
    }

    [Fact]
    public void Nothing_breaking_means_no_impact_search_and_a_dropped_table_means_all_of_it()
    {
        SchemaDiff.ImpactColumns(new[] { new SchemaChange("retyped", "a", "integer", "bigint", false), new SchemaChange("added", "b", null, "text", false) }).Should().BeNull();
        SchemaDiff.ImpactColumns(Array.Empty<SchemaChange>()).Should().BeNull();
        SchemaDiff.ImpactColumns(new[] { new SchemaChange("dropped", "", null, null, true) }).Should().BeEmpty();
        SchemaDiff.ImpactColumns(new[] { new SchemaChange("removed", "a", "text", null, true), new SchemaChange("retyped", "A", "text", "integer", true), new SchemaChange("added", "z", null, "text", false) })
            .Should().Equal("a");
    }

    private static GraphTableRow Row(string key, bool removed = false) => new() { Key = key, Name = key, Removed = removed };

    [Fact]
    public void When_the_source_cannot_be_asked_an_untouched_table_keeps_its_snapshot()
    {
        // a non-Postgres source: the run did not touch a or b, but the graph still has both
        var graph = new Dictionary<string, GraphTableRow> { ["a"] = Row("a"), ["b"] = Row("b"), ["c"] = Row("c", removed: true) };
        SchemaDriftService.DroppedKeys(new[] { "a", "b", "c", "gone" }, graph, null).Should().BeEquivalentTo(new[] { "c", "gone" });
    }

    [Fact]
    public void A_failed_refresh_stores_a_plain_message_not_the_raw_error()
    {
        var v = SchemaDiff.Judge(10, 0, true, "Npgsql.NpgsqlException (0x80004005): Failed to connect to 10.1.2.3:5432");
        v.Status.Should().Be("failed");
        v.Reason.Should().Be(SchemaDiff.FailedMessage);
    }

    [Fact]
    public void Plain_error_hides_stored_raw_text()
    {
        API.Controllers.SchemaDriftController.PlainError(new() { Status = "failed", Error = "The change check could not run: connection to 10.0.0.1 refused" })
            .Should().Be(SchemaDiff.FailedMessage);
        API.Controllers.SchemaDriftController.PlainError(new() { Status = "failed", Error = "The refresh returned no tables, so nothing was compared." })
            .Should().Be("The refresh returned no tables, so nothing was compared.");
        API.Controllers.SchemaDriftController.PlainError(new() { Status = "suspect", Error = "Only 2 of 20 known tables came back; removals were not reported." })
            .Should().StartWith("Only 2 of 20");
        API.Controllers.SchemaDriftController.PlainError(new() { Status = "ok" }).Should().BeNull();
    }

    [Fact]
    public void A_kpi_name_is_listed_once()
    {
        var r = SchemaImpactService.Finish(new[]
        {
            new ImpactItem("KPI", "k1", "Revenue", null, null, "amount", "uses amount"),
            new ImpactItem("KPI", "k2", "Revenue", null, null, "amount", "through view v"),
            new ImpactItem("KPI", "k3", "Margin", null, null, "amount", "uses amount"),
            new ImpactItem("board", "b1", "Revenue", null, null, null, "built on orders"),
        }, 0);
        r.Items.Where(i => i.Type == "KPI").Select(i => i.Name).Should().BeEquivalentTo(new[] { "Margin", "Revenue" });
        r.Items.Should().HaveCount(3);
    }
}
