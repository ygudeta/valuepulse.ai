using System.Reflection;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.Models.Graph.Semantic;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Computed properties: the checks that run at save (types, cycles) and the safety of what is compiled.</summary>
public class ComputedPropertyTests
{
    private static readonly BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Static;

    private static string Typed(string rule, string label, string kind, string expr, string op, string? value, string dialect = "postgres", string temporal = "")
    {
        try
        {
            return (string)typeof(OntologyGraphExplorerService).GetMethod("Typed", Any)!
                .Invoke(null, new object?[] { rule, label, kind, temporal, expr, op, value, dialect })!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is ExploreException e) { throw e; }
    }

    private static void Cycles(List<ComputedProperty> rules)
    {
        try { typeof(OntologyGraphExplorerService).GetMethod("CheckCycles", Any)!.Invoke(null, new object[] { rules }); }
        catch (TargetInvocationException ex) when (ex.InnerException is ExploreException e) { throw e; }
    }

    private static ComputedProperty Rule(string name, params string[] uses) => new()
    {
        Id = "computed." + name, Name = name,
        Conditions = uses.Select(u => new ComputedCondition { Kind = "computed", Computed = u, Value = "true" }).ToList(),
    };

    [Fact]
    public void Names_that_differ_only_in_punctuation_make_the_same_rule_id()
    {
        // ValidateAsync refuses a new rule whose generated id is taken, so these cannot overwrite each other
        var slug = typeof(OntologyGraphExplorerService).GetMethod("Slug", Any)!;
        Assert.Equal(slug.Invoke(null, new object[] { "At risk" }), slug.Invoke(null, new object[] { "At-risk" }));
    }

    [Fact]
    public void A_date_compared_with_text_names_the_rule_the_property_and_the_expected_type()
    {
        var ex = Assert.Throws<ExploreException>(() => Typed("At risk", "Last order", "date", "r.\"d\"", "gt", "banana"));
        Assert.Equal(400, ex.Status);
        Assert.Contains("At risk", ex.Message);
        Assert.Contains("Last order", ex.Message);
        Assert.Contains("Expected a date", ex.Message);
    }

    [Fact]
    public void A_count_compared_with_a_word_expects_a_number()
    {
        var ex = Assert.Throws<ExploreException>(() => Typed("At risk", "Number of Complaint records", "number", "(SELECT 1)", "gt", "many"));
        Assert.Contains("At risk", ex.Message);
        Assert.Contains("Number of Complaint records", ex.Message);
        Assert.Contains("Expected a number", ex.Message);
    }

    [Fact]
    public void An_operator_that_does_not_fit_the_type_is_refused()
    {
        var ex = Assert.Throws<ExploreException>(() => Typed("R", "Name", "text", "r.\"n\"", "gt", "5"));
        Assert.Contains("Name", ex.Message);
        Assert.Throws<ExploreException>(() => Typed("R", "Amount", "number", "r.\"a\"", "contains", "5"));
        Assert.Throws<ExploreException>(() => Typed("R", "Active", "bool", "r.\"a\"", "gt", "true"));
    }

    [Fact]
    public void Sql_in_a_value_is_a_quoted_literal_or_a_refusal_never_run()
    {
        var text = Typed("R", "Name", "text", "r.\"n\"", "eq", "x'; DROP TABLE t; --");
        Assert.Equal("r.\"n\" = 'x''; DROP TABLE t; --'", text);
        var back = Typed("R", "Name", "text", "r.\"n\"", "eq", "x\\'; DROP TABLE t", "mysql");
        Assert.Equal("r.\"n\" = 'x\\\\''; DROP TABLE t'", back);
        Assert.Throws<ExploreException>(() => Typed("R", "Amount", "number", "r.\"a\"", "eq", "1; DROP TABLE t"));
        Assert.Throws<ExploreException>(() => Typed("R", "When", "date", "r.\"a\"", "eq", "2020-01-01'; DROP TABLE t"));
        Assert.Throws<ExploreException>(() => Typed("R", "When", "date", "r.\"a\"", "withinDays", "90; DROP"));
    }

    [Fact]
    public void Days_become_a_typed_date_bound()
    {
        var within = Typed("R", "Order date", "date", "l.\"d\"", "withinDays", "90");
        var older = Typed("R", "Order date", "date", "l.\"d\"", "olderThanDays", "90");
        var cut = DateTime.UtcNow.Date.AddDays(-90).ToString("yyyy-MM-dd");
        Assert.Equal($"l.\"d\" >= DATE '{cut}'", within);
        Assert.Equal($"l.\"d\" < DATE '{cut}'", older);
    }

    [Fact]
    public void A_rule_that_needs_its_own_result_through_another_is_refused_naming_both()
    {
        var ex = Assert.Throws<ExploreException>(() => Cycles(new() { Rule("At risk", "Priority"), Rule("Priority", "At risk") }));
        Assert.Contains("\"At risk\"", ex.Message);
        Assert.Contains("\"Priority\"", ex.Message);
        Assert.Contains("depends on itself", ex.Message);
    }

    [Fact]
    public void A_rule_that_uses_itself_is_refused_and_a_chain_is_allowed()
    {
        Assert.Throws<ExploreException>(() => Cycles(new() { Rule("Loop", "Loop") }));
        Cycles(new() { Rule("A", "B"), Rule("B", "C"), Rule("C") });
    }

    [Fact]
    public void A_hidden_input_is_explained_without_its_wording_or_value()
    {
        var e = new ComputedExplanation("At risk", "Customer", "7", "Acme", null, "Whether Acme is at risk can't be shown to you.", "all",
            new() { new ComputedExplainItem("Part of this rule uses information you can't see.", true, null, null, null, null) },
            "Part of this rule uses information you can't see, so that part is hidden.");
        var text = OntologyGraphExplorerService.ExplanationText(e);
        Assert.Contains("can't see", text);
        Assert.DoesNotContain("credit", text, StringComparison.OrdinalIgnoreCase);
    }
}
