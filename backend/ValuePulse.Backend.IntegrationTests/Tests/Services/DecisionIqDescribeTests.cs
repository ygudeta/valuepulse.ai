using System.Text.Json;
using ValuePulse.Backend.API.Services.DecisionIq;
using ValuePulse.Backend.Models.Graph.Semantic;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>"Describe it in words": every part of a request lands in exactly one group, and nothing is invented.</summary>
public class DecisionIqDescribeTests
{
    private const string CrewSpec = """
    {
      "id": "crew_recovery", "name": "Crew recovery", "category": "Airline", "problem": "MIP",
      "description": "Cover the seats of pilots who cannot fly with reserves, at the lowest cost, every duty respecting the crew rules.",
      "datasets": [
        {"name": "flights", "label": "Flights", "required": true, "hints": ["flight"], "fields": [{"name": "id", "label": "Flight id", "type": "string", "required": true}]},
        {"name": "crew", "label": "Crew members", "required": true, "hints": ["crew", "pilot"], "fields": [{"name": "id", "label": "Crew id", "type": "string", "required": true}]}
      ],
      "params": [],
      "objectives": [
        {"name": "total_cost", "label": "Cancellation + crew cost", "sense": "min", "description": "Cancellations, reserve call-outs and extra pay."},
        {"name": "cancellations", "label": "Cancelled flights", "sense": "min", "description": ""},
        {"name": "reserves_used", "label": "Reserves called out", "sense": "min", "description": ""}
      ],
      "rules": {"subject": "crew", "kinds": ["max_duty_span", "max_work_in_duty", "min_rest_before_duty", "qualification"]}
    }
    """;

    private static DatasetBinding Bind(string ds, string key, string name) =>
        new() { Dataset = ds, EntityKey = key, EntityName = name, TableId = "t-" + key, Fields = new() { ["id"] = "id" } };

    private static TemplateCandidate Crew(Dictionary<string, List<DatasetBinding>>? ties = null, Dictionary<string, string>? unreadable = null, bool crewBound = true)
    {
        var raw = JsonDocument.Parse(CrewSpec).RootElement.Clone();
        var spec = raw.Deserialize<TemplateSpecDto>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var bound = new List<DatasetBinding> { Bind("flights", "e-flights", "Flights") };
        if (crewBound) bound.Add(Bind("crew", "e-crew", "Crew Member"));
        return new TemplateCandidate { Spec = spec, Raw = raw, Suggested = bound, Ties = ties ?? new(), Unreadable = unreadable ?? new() };
    }

    private static DecisionRule Rule(string kind, double limit, string name, bool enabled = true) => new()
    {
        Id = "r-" + kind, Name = name, Kind = kind, AppliesTo = "e-crew", Enabled = enabled,
        Params = JsonDocument.Parse($"{{\"limit\": {limit}}}").RootElement.Clone(),
    };

    private static List<DecisionRule> Rules => new() { Rule("max_duty_span", 9, "Max duty length"), Rule("min_rest_before_duty", 12, "Min rest") };

    private static DescribeProposal Describe(string text, List<TemplateCandidate>? templates = null, List<DecisionRule>? rules = null, DescribeAnswer? answer = null) =>
        DecisionIqDescribe.Propose(text, answer, RequestParser.Parse(text), templates ?? new() { Crew() }, rules ?? Rules);

    [Theory]
    [InlineData("serve at least 95% of demand", "min_fill_rate", 95.0)]
    [InlineData("no supplier above 60 percent of volume", "max_source_share", 60.0)]
    [InlineData("keep capacity utilisation under 85%", "max_capacity_utilization", 85.0)]
    public void A_percent_limit_is_read_as_a_percentage_rule(string words, string metric, double limit)
    {
        var part = RequestParser.Read(words);
        Assert.Equal("constraint", part.Kind);
        Assert.Equal(metric, part.Metric);
        Assert.Equal(limit, part.Limit);
    }

    [Fact]
    public void A_request_that_matches_a_template_gets_bindings_objective_and_rules()
    {
        var p = Describe("assign crews to flights at lowest cost, nobody over 9 hours, 12 hours rest");
        Assert.True(p.Runnable);
        Assert.Equal("crew_recovery", p.Template);
        Assert.Null(p.Question);
        Assert.Equal(2, p.Bindings.Count);
        Assert.Equal("total_cost", p.Objective!.Value.GetProperty("kpi").GetString());
        Assert.Contains(p.Review, r => r.Kind == "rule" && r.Landed!.Contains("Min rest") && r.Group == ReviewItem.Included);
        // "nobody over 9 hours" does not say whether it is duty length or flying time: said as an assumption, not hidden
        Assert.Contains(p.Review, r => r.Kind == "rule" && r.Group == ReviewItem.Assumed && r.Note!.Contains("longest duty"));
        Assert.Empty(p.Review.Where(r => r.Group == ReviewItem.NotIncluded));
    }

    [Fact]
    public void Every_part_is_in_exactly_one_group_and_the_counts_add_up()
    {
        var p = Describe("assign crews to flights at lowest cost, nobody over 9 hours, 12 hours rest, crews must be rotated by seniority");
        Assert.Equal(p.Review.Count, p.Included + p.Assumed + p.NotIncluded);
        Assert.Equal(p.Review.Count, p.Review.Select(r => r.Id).Distinct().Count());
        foreach (var part in new[] { "assign crews to flights at lowest cost", "nobody over 9 hours", "12 hours rest", "crews must be rotated by seniority" })
            Assert.Single(p.Review, r => r.Part == part);
    }

    [Fact]
    public void An_unsupported_constraint_is_listed_as_not_included_with_a_reason()
    {
        var p = Describe("assign crews to flights at lowest cost, nobody over 9 hours, crews must be rotated by seniority");
        var item = Assert.Single(p.Review, r => r.Part == "crews must be rotated by seniority");
        Assert.Equal(ReviewItem.NotIncluded, item.Group);
        Assert.False(string.IsNullOrWhiteSpace(item.Note));
        Assert.Null(item.Landed);
    }

    [Fact]
    public void A_limit_that_differs_from_the_ontology_rule_is_not_included_rather_than_silently_changed()
    {
        var p = Describe("assign crews to flights at lowest cost, 14 hours rest");
        var item = Assert.Single(p.Review, r => r.Part == "14 hours rest");
        Assert.Equal(ReviewItem.NotIncluded, item.Group);
        Assert.Contains("12", item.Note);
    }

    [Fact]
    public void A_limit_with_no_enabled_ontology_rule_is_not_included()
    {
        var p = Describe("assign crews to flights at lowest cost, 12 hours rest", rules: new() { Rule("min_rest_before_duty", 12, "Min rest", enabled: false) });
        Assert.Equal(ReviewItem.NotIncluded, Assert.Single(p.Review, r => r.Part == "12 hours rest").Group);
    }

    [Fact]
    public void An_ambiguous_objective_asks_one_question_and_the_answer_becomes_an_assumption()
    {
        var first = Describe("crew recovery, minimise it");
        Assert.NotNull(first.Question);
        Assert.Equal("objective", first.Question!.Kind);
        Assert.InRange(first.Question.Options.Count, 2, 4);
        Assert.Empty(first.Review);

        var second = Describe("crew recovery, minimise it", answer: new DescribeAnswer { Kind = "objective", Value = "cancellations" });
        Assert.Null(second.Question);
        var item = Assert.Single(second.Review, r => r.Kind == "objective");
        Assert.Equal(ReviewItem.Assumed, item.Group);
        Assert.Equal("cancellations", second.Objective!.Value.GetProperty("kpi").GetString());
    }

    [Fact]
    public void Two_equally_good_datasets_ask_one_question_and_the_answer_picks_the_binding()
    {
        var ties = new Dictionary<string, List<DatasetBinding>> { ["crew"] = new() { Bind("crew", "e-crew", "Crew Member"), Bind("crew", "e-pilots", "Pilot Roster") } };
        var text = "assign crews to flights at lowest cost";
        var first = Describe(text, new() { Crew(ties) });
        Assert.Equal("dataset", first.Question!.Kind);
        Assert.Equal("crew", first.Question.Dataset);

        var answered = Describe(text, new() { Crew(ties) }, answer: new DescribeAnswer { Kind = "dataset", Dataset = "crew", Value = "e-pilots" });
        Assert.Null(answered.Question);
        Assert.Equal("e-pilots", answered.Bindings.Single(b => b.Dataset == "crew").EntityKey);
        Assert.Contains(answered.Review, r => r.Kind == "data" && r.Group == ReviewItem.Assumed);
    }

    [Fact]
    public void A_dataset_the_person_cannot_read_is_never_bound_and_says_so()
    {
        var p = Describe("assign crews to flights at lowest cost", new() { Crew(unreadable: new() { ["crew"] = "Crew Member" }, crewBound: false) });
        Assert.DoesNotContain(p.Bindings, b => b.Dataset == "crew");
        var item = Assert.Single(p.Review, r => r.Kind == "data" && r.Part == "Crew members");
        Assert.Equal(ReviewItem.NotIncluded, item.Group);
        Assert.Contains("You cannot read Crew Member", item.Note);
    }

    [Fact]
    public void An_unreadable_dataset_is_not_replaced_by_the_next_closest_entity()
    {
        // readable-only matching fell back to another entity for "crew" (e.g. Aircraft → Disruption on the airline product)
        var c = Crew(ties: new() { ["crew"] = new() { Bind("crew", "e-roster", "Roster"), Bind("crew", "e-staff", "Staff") } });
        c.Suggested.RemoveAll(b => b.Dataset == "crew");
        c.Suggested.Add(Bind("crew", "e-roster", "Roster"));
        var best = new List<DatasetBinding> { Bind("flights", "e-flights", "Flights"), Bind("crew", "e-crew", "Crew Member") };
        DecisionIqDescribe.WithholdUnreadable(c, best, new Dictionary<string, string> { ["e-crew"] = "Crew Member" });

        Assert.Equal("Crew Member", c.Unreadable["crew"]);
        Assert.False(c.Ties.ContainsKey("crew"));
        var p = Describe("assign crews to flights at lowest cost", new() { c });
        Assert.Null(p.Question);
        Assert.DoesNotContain(p.Bindings, b => b.Dataset == "crew");
        Assert.Contains(p.Bindings, b => b.Dataset == "flights");
        var item = Assert.Single(p.Review, r => r.Kind == "data" && r.Part == "Crew members");
        Assert.Equal(ReviewItem.NotIncluded, item.Group);
        Assert.Contains("You cannot read Crew Member", item.Note);
    }

    [Fact]
    public void Readable_datasets_keep_their_bindings_when_another_entity_is_unreadable()
    {
        var c = Crew();
        DecisionIqDescribe.WithholdUnreadable(c, new List<DatasetBinding> { Bind("flights", "e-flights", "Flights"), Bind("crew", "e-crew", "Crew Member") },
            new Dictionary<string, string> { ["e-airport"] = "Airport" });
        Assert.Equal(2, c.Suggested.Count);
        Assert.Empty(c.Unreadable);
    }

    [Fact]
    public void A_request_no_template_fits_builds_nothing_and_lists_every_part_as_not_included()
    {
        var p = Describe("plan the office christmas party catering, nothing over 40 euros");
        Assert.False(p.Runnable);
        Assert.Null(p.Template);
        Assert.Empty(p.Bindings);
        Assert.Contains("No existing template fits", p.TemplateReason);
        Assert.Equal(RequestParser.Parse("plan the office christmas party catering, nothing over 40 euros").Count, p.Review.Count);
        Assert.All(p.Review, r => Assert.Equal(ReviewItem.NotIncluded, r.Group));
    }

    [Fact]
    public void The_proposer_is_deterministic_and_never_runs_or_saves_anything()
    {
        var a = Describe("assign crews to flights at lowest cost, nobody over 9 hours, 12 hours rest");
        var b = Describe("assign crews to flights at lowest cost, nobody over 9 hours, 12 hours rest");
        Assert.Equal(JsonSerializer.Serialize(a), JsonSerializer.Serialize(b));
    }

    [Theory]
    [InlineData("nobody over 9 hours", "max_duty_span", 9)]
    [InlineData("12 hours rest", "min_rest_before_duty", 12)]
    [InlineData("no more than 6 days in a row", "max_consecutive_duty_days", 6)]
    [InlineData("at most 4 legs per duty", "max_tasks_in_duty", 4)]
    [InlineData("no more than 8 hours of flying", "max_work_in_duty", 8)]
    public void Limits_are_read_into_the_rule_shapes_DecisionIQ_enforces(string text, string metric, double limit)
    {
        var p = Assert.Single(RequestParser.Parse(text));
        Assert.Equal("constraint", p.Kind);
        Assert.Equal(metric, p.Metric);
        Assert.Equal(limit, p.Limit);
    }
}
