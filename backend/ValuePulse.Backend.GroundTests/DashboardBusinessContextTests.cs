using ValuePulse.Backend.API.Hubs.Dashboard;

namespace GroundTests;

public class DashboardBusinessContextTests
{
    private const string Glossary = """
# 🧭 Business Glossary – Flight

**Definition:**
The Flight dataset is a daily record of each commercial flight operation.
It supports schedule reliability.

---

## ⚙️ Business Rules

- **Grain:** Each row represents one flight operation on one date.
- **Null meaning:** A `delay_minutes` value of 0 means the flight departed within its scheduled window.

## 📈 KPIs Powered by This Dataset

| Category | Example KPIs | Description |
|---|---|---|
| Operational Efficiency | On-Time Performance, Delay Rate, Average Delay Minutes | Measures schedule reliability |

## Metrics we track

| KPI | Definition | Formula |
|---|---|---|
| Disrupted Flight Share | Share of flights linked to a disruption | COUNT(CASE WHEN disruption_id IS NOT NULL THEN 1 END) / NULLIF(COUNT(*), 0) |

- **Turnaround Time**: minutes between arrival and next departure (formula: AVG(turn_minutes))

## 💡 Questions This Dataset Helps Answer

"Which routes have the highest delays?"
""";

    [Fact]
    public void Parses_definition_rules_kpis_and_questions()
    {
        var g = GlossaryParser.Parse(Glossary);
        g.Definition.Should().Be("The Flight dataset is a daily record of each commercial flight operation. It supports schedule reliability.");
        g.Rules.Should().HaveCount(2);
        g.Rules[1].Should().StartWith("Null meaning:");
        g.Kpis.Select(k => k.Name).Should().Contain(new[] { "On-Time Performance", "Delay Rate", "Average Delay Minutes", "Disrupted Flight Share", "Turnaround Time" });
        g.Kpis.Single(k => k.Name == "Delay Rate").Category.Should().Be("Operational Efficiency");
        g.Kpis.Single(k => k.Name == "Disrupted Flight Share").Formula.Should().StartWith("COUNT(CASE WHEN disruption_id");
        g.Kpis.Single(k => k.Name == "Turnaround Time").Formula.Should().Be("AVG(turn_minutes))");
        g.Questions.Should().ContainSingle().Which.Should().Be("Which routes have the highest delays?");
    }

    [Fact]
    public void Empty_glossary_is_empty() => GlossaryParser.Parse(null).IsEmpty.Should().BeTrue();

    [Theory]
    // same business metric
    [InlineData("On-Time Performance", "On-Time Performance Rate", "COUNT(CASE WHEN delay_minutes = 0 THEN 1 END) / NULLIF(COUNT(*), 0)", true)]
    [InlineData("Load Factor", "Average Load Factor", "AVG(load_factor)", true)]
    [InlineData("Cancellation Rate", "cancellation_rate", "COUNT(CASE WHEN status='cancelled' THEN 1 END) * 1.0 / NULLIF(COUNT(*), 0)", true)]
    [InlineData("FAR 117 Compliance Rate", "FAR 117 Compliance Rate", "SUM(x) / NULLIF(COUNT(x), 0)", true)]
    // must NOT match: the formula does something else
    [InlineData("Average Delay Minutes", "delay_minutes", "SUM(delay_minutes)", false)]
    [InlineData("Affected Flights per Event", "Total Affected Flights", "SUM(affected_flights)", false)]
    [InlineData("Route Revenue per Flight", "Total Route Revenue", "SUM(revenue)", false)]
    [InlineData("Delay Rate", "ground_delay_program_rate_pct", "SUM(CASE WHEN g THEN 1 END) * 100.0 / NULLIF(COUNT(*), 0)", false)]
    [InlineData("MEL Deferral Rate", "mel_event_count", "SUM(CASE WHEN mel_item THEN 1 ELSE 0 END)", false)]
    [InlineData("Passengers Booked per Flight", "passengers_booked", "SUM(passengers_booked)", false)]
    [InlineData("Delay Rate", "average_delay_minutes", "AVG(delay_minutes)", false)]
    [InlineData("Route Revenue per Flight", "revenue_per_route", "SUM(revenue) / NULLIF(COUNT(DISTINCT route_code), 0)", false)]
    [InlineData("Passengers Booked per Flight", "average_passengers_per_flight", "AVG(passengers_booked)", true)]
    [InlineData("Delay Rate", "delay_rate", "COUNT(CASE WHEN delay_minutes > 0 THEN 1 END) * 1.0 / NULLIF(COUNT(*), 0)", true)]
    public void Matches_only_when_name_and_formula_agree(string business, string candidate, string formula, bool expected) =>
        (BusinessNames.Similarity(business, candidate, formula) >= 0.6).Should().Be(expected);

    [Fact]
    public void Recognises_business_terms_in_a_request()
    {
        var words = BusinessNames.Words("Flight operations performance: on-time rate, delays and disruption causes by airport");
        BusinessNames.MentionedIn("On-Time Performance", words).Should().BeTrue();
        BusinessNames.MentionedIn("Disruption", words).Should().BeTrue();
        BusinessNames.MentionedIn("Maintenance Event", words).Should().BeFalse();
    }
}
