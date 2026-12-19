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

    // ---- permission filtering of the impact list (A13)

    [Fact]
    public void Products_the_viewer_cannot_open_are_counted_never_named()
    {
        var products = new[] { ("1", "Sales", (string?)"Ana"), ("2", "Secret payroll", (string?)"Tom"), ("3", "Orders", (string?)null) };
        var (shown, hidden) = SchemaImpactService.OpenableProducts(products, id => id != "2", null);
        shown.Select(i => i.Name).Should().Equal("Sales", "Orders");
        hidden.Should().Be(1);
        shown.Should().NotContain(i => i.Name.Contains("Secret"));
        shown[0].Owner.Should().Be("Ana");
        shown[0].Route.Should().Be("/products/1");
    }

    [Fact]
    public void A_viewer_with_no_access_sees_an_empty_list_and_a_count()
    {
        var (shown, hidden) = SchemaImpactService.OpenableProducts(new[] { ("1", "A", (string?)null), ("2", "B", (string?)null) }, _ => false, null);
        var r = SchemaImpactService.Finish(shown, hidden);
        r.Items.Should().BeEmpty();
        r.Hidden.Should().Be(2);
    }

    [Fact]
    public void Finish_lists_each_item_once_in_a_stable_order()
    {
        var a = new ImpactItem("board", "9", "Zeta", null, null, null, "x");
        var b = new ImpactItem("board", "9", "Zeta", null, null, null, "again");
        var c = new ImpactItem("KPI", "k1", "Revenue", null, null, "amount", "uses amount");
        var r = SchemaImpactService.Finish(new[] { a, b, c }, 0);
        r.Items.Should().HaveCount(2);
        r.Items.Select(i => i.Name).Should().BeEquivalentTo(new[] { "Zeta", "Revenue" });
    }

    // ---- failed single table must not look like a dropped table

    private static GraphTableRow Row(string key, bool removed = false) => new() { Key = key, Name = key, Removed = removed };

    [Fact]
    public void A_table_still_at_the_source_is_not_dropped_even_if_the_run_did_not_touch_it()
    {
        var graph = new Dictionary<string, GraphTableRow> { ["a"] = Row("a"), ["b"] = Row("b") };
        var gone = SchemaDriftService.DroppedKeys(new[] { "a", "b" }, graph, new HashSet<string> { "a" });
        gone.Should().BeEquivalentTo(new[] { "b" });
    }

    [Fact]
    public void A_table_removed_from_the_graph_is_dropped_whatever_the_source_says()
    {
        var graph = new Dictionary<string, GraphTableRow> { ["a"] = Row("a", removed: true) };
        SchemaDriftService.DroppedKeys(new[] { "a", "missing" }, graph, new HashSet<string> { "a", "missing" }).Should().BeEquivalentTo(new[] { "a", "missing" });
    }

    [Fact]
    public void Columns_not_written_this_run_but_still_at_the_source_are_kept()
    {
        var cols = new[]
        {
            new GraphColumnRow { Name = "id", Type = "int", Seen = 200 },
            new GraphColumnRow { Name = "Note", Type = "text", Seen = 50 },   // not touched by this run
            new GraphColumnRow { Name = "old", Type = "text", Seen = 50 },    // really gone
        };
        var kept = SchemaDriftService.ColumnsToCompare(cols, 100, new HashSet<string> { "id", "note" });
        kept.Select(c => c.Name).Should().Equal("id", "Note");
        SchemaDriftService.ColumnsToCompare(cols, 100, null).Select(c => c.Name).Should().Equal("id");
    }

    // ---- PulseIQ question

    [Theory]
    [InlineData("What breaks if I remove the status column from orders?", "remove", "status", "orders")]
    [InlineData("which dashboards are affected if I drop column amount in public.sales", "remove", "amount", "public.sales")]
    [InlineData("what would break if I rename the region column on customers", "rename", "region", "customers")]
    [InlineData("What breaks if I remove status from orders?", "remove", "status", "orders")]
    [InlineData("what breaks if I drop amount from public_sales", "remove", "amount", "public_sales")]
    public void The_pulseiq_question_is_understood(string text, string action, string column, string table)
    {
        var q = SchemaImpactQuestion.Parse(text);
        q.Should().NotBeNull();
        q!.Action.Should().Be(action);
        q.Column.Should().Be(column);
        q.Table.Should().Be(table);
    }

    [Theory]
    [InlineData("what is the total revenue by region?")]
    [InlineData("remove the status column from orders")]
    [InlineData("")]
    public void Other_questions_are_not_taken(string text) => SchemaImpactQuestion.Parse(text).Should().BeNull();

    [Fact]
    public void The_answer_names_what_is_affected_and_only_counts_the_rest()
    {
        var r = new ImpactResult(new List<ImpactItem> { new("board", "1", "Sales board", "/b/1", "Ana", null, "built on orders") }, 2, SchemaImpactService.Basis);
        var md = SchemaImpactQuestion.Render(new SchemaQuestion("remove", "status", "orders"), r);
        md.Should().Contain("Sales board").And.Contain("owner Ana").And.Contain("2 more items you do not have access to");
        md.Should().Contain("nothing was changed");
    }
}
