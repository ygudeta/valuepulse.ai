using FluentAssertions;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.Models.API.Semantic;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// PulseIQ multi-source answer CONTENT, from the Acme Air showcase: tiles that agree with the text (#4 disruptions,
/// #9 Denver), follow-ups made standalone for the web (#9), general requests answered without sources (#8), a data
/// question whose only product is locked (#16), DecisionIQ only for plans (#6), on-time computed not refused (#7),
/// the combined headline, the audit detail and wiki verification on edit. Pure rules; no services.
/// </summary>
public class PulseIqAnswerContentTests
{
    // ------------------------------------------------------------------ #2 tiles vs text (showcase #4)

    // the answer's SQL as it ran: ranked by cancelled + delayed arrivals, a measure no column holds
    private const string DisruptionsSql = "WITH \"cte_aggregation\" AS (SELECT \"c\".\"flight_date\" AS \"flight_date\", COUNT(\"c\".\"flight_id\") AS \"flight_count\", " +
        "SUM(CASE WHEN \"c\".\"cancelled\" THEN 1 ELSE 0 END) AS \"cancelled_flight_count\", COUNT(CASE WHEN \"c\".\"arr_delay_minutes\" > 15 THEN 1 END) AS \"delayed_arrival_count\" " +
        "FROM \"cte_cleaning\" AS \"c\" GROUP BY \"c\".\"flight_date\") SELECT \"a\".\"flight_date\", \"a\".\"cancelled_flight_count\", \"a\".\"delayed_arrival_count\", \"a\".\"flight_count\", " +
        "ROUND(((\"a\".\"cancelled_flight_count\" + \"a\".\"delayed_arrival_count\") * 1.0) / NULLIF(\"a\".\"flight_count\", 0), 4) AS \"disruption_rate\" FROM \"cte_aggregation\" AS \"a\" " +
        "ORDER BY (\"a\".\"cancelled_flight_count\" + \"a\".\"delayed_arrival_count\") DESC, \"a\".\"flight_date\" LIMIT 20";

    // the product's text in the showcase
    private const string DisruptionsText = "Sept 2 had the most disruptions with 16 (25.81% of 62 flights), but Sept 4 had the highest rate at 25.86% (15 of 58). " +
        "Across all 7 dates, 90 disruptions (82 delayed arrivals and 8 cancelled flights) hit 428 flights, a 21.03% rate. Sept 5 was the calmest day with 9 disruptions (14.52%).";

    // per flight date: delayed arrivals (total 82, highest 15 on Sep 2, lowest 9) and cancelled flights (total 8)
    private static readonly (string Day, double Delayed, double Cancelled)[] Days =
    {
        ("2026-09-01", 12, 1), ("2026-09-02", 15, 1), ("2026-09-03", 9, 2), ("2026-09-04", 13, 2), ("2026-09-05", 9, 0), ("2026-09-06", 12, 1), ("2026-09-07", 12, 1),
    };

    private static AnswerFigures Column(string measure, Func<(string Day, double Delayed, double Cancelled), double> v)
    {
        var vals = Days.Select(d => (d.Day, V: v(d))).ToList();
        var max = vals.Max(x => x.V);
        var min = vals.Min(x => x.V);
        return new AnswerFigures
        {
            Measure = measure, Rows = 7, Total = vals.Sum(x => x.V), Average = vals.Average(x => x.V), Max = max, Min = min,
            MaxLabel = vals.First(x => x.V == max).Day, MinLabel = vals.First(x => x.V == min).Day,
        };
    }

    private static AnswerFigures Disruptions() =>
        AnswerFiguresCheck.Composite("Flight disruptions", "Count of cancelled flights plus count of flights arriving more than 15 minutes late",
            Days.Select(d => ((string?)d.Day, d.Delayed + d.Cancelled)).ToList())!;

    [Fact]
    public void A_ranking_by_a_sum_of_columns_is_recognised()
    {
        AnswerFiguresCheck.RankedBySum(DisruptionsSql).Should().BeEquivalentTo(new[] { "cancelled_flight_count", "delayed_arrival_count" });
        AnswerFiguresCheck.RankedBy(DisruptionsSql).Should().BeNull("the ranking is an expression, not one column");
        AnswerFiguresCheck.RankedBySum("SELECT a, b FROM t ORDER BY b DESC").Should().BeNull();
    }

    [Fact]
    public void Disruption_tiles_show_the_sum_the_text_is_about()
    {
        var composite = Disruptions();
        composite.Total.Should().Be(90);
        composite.Max.Should().Be(16);
        composite.MaxLabel.Should().Be("2026-09-02");

        var f = AnswerFiguresCheck.Reconcile(new List<AnswerFigures>
        {
            composite,
            Column("Delayed arrival count", d => d.Delayed),
            Column("Cancelled flight count", d => d.Cancelled),
        }, DisruptionsText)!;
        f.Measure.Should().Be("Flight disruptions");
        f.Total.Should().Be(90);
        f.Max.Should().Be(16);
        f.MaxLabel.Should().Be("2026-09-02");
        f.Min.Should().Be(9);
    }

    [Fact]
    public void Without_the_sum_a_highest_tile_the_text_contradicts_is_dropped()
    {
        // the showcase: tile "highest delayed arrival count 15 · Sep 2" while the text says Sept 2 had 16. The 15 elsewhere
        // in the text ("15 of 58", about Sept 4) doesn't make the tile right
        var f = AnswerFiguresCheck.Reconcile(new List<AnswerFigures> { Column("Delayed arrival count", d => d.Delayed) }, DisruptionsText)!;
        f.Total.Should().Be(82, "the text quotes 82 delayed arrivals");
        f.Max.Should().BeNull();
        f.MaxLabel.Should().BeNull();
    }

    [Fact]
    public void Only_the_metric_s_own_measure_carries_its_definition()
    {
        const string metric = "Flight disruptions (cancelled plus delayed arrivals) by flight date";
        AnswerFiguresCheck.MetricHead(metric).Should().Be("Flight disruptions");
        // "delayed arrival count" shares "delayed" with the qualifier only: it must not read "cancelled plus delayed"
        AnswerFiguresCheck.DefinitionOwner(new[] { "delayed_arrival_count", "cancelled_flight_count", "flight_count" }, metric).Should().BeNull();
        AnswerFiguresCheck.DefinitionOwner(new[] { "delayed_arrival_count", "cancelled_flight_count" }, metric, "Flight disruptions").Should().Be("Flight disruptions");
        AnswerFiguresCheck.DefinitionOwner(new[] { "cancelled_flights", "disrupted_flights" }, metric).Should().Be("disrupted_flights");
        AnswerFiguresCheck.DefinitionOwner(new[] { "flight_count", "total_passengers" }, "Flights operated by route").Should().Be("flight_count");
    }

    [Fact]
    public void Dates_are_matched_however_the_text_writes_them()
    {
        AnswerFiguresCheck.LabelVariants("2026-09-02").Should().Contain(new[] { "Sept 2", "Sep 2", "September 2" });
        AnswerFiguresCheck.Contradicted("Sept 20 was busy with 30 flights.", "2026-09-02", 15, "number").Should().BeFalse("Sept 20 is another day");
        AnswerFiguresCheck.Contradicted("Sept 2 had 15 delayed arrivals.", "2026-09-02", 15, "number").Should().BeFalse();
        AnswerFiguresCheck.Contradicted("MSP leads with 12 cancelled or diverted.", "MSP", 10, "number").Should().BeTrue();
    }

    // ------------------------------------------------------------------ #3 on-time computed, not refused (showcase #7)

    [Fact]
    public void A_rate_the_trace_could_only_proxy_goes_to_the_sql_answer()
    {
        var refused = new InvestigationResult
        {
            Headline = "We can't say. The U.S. average on-time rate isn't in our data. As a proxy, 420 of 428 flights (98%) weren't cancelled.",
            NotInData = new() { "No explicit on-time flag exists; on-time must be derived from departure/arrival delay minutes and cancelled (a proxy)" },
        };
        AgentOrchestrator.NeedsComputedMetric("Is our on-time rate better than the U.S. average?", refused).Should().BeTrue();
        var counted = new InvestigationResult { Headline = "Ground stops at DEN cancelled 14 flights.", NotInData = new() };
        AgentOrchestrator.NeedsComputedMetric("Which ground stops caused the most cancellations?", counted).Should().BeFalse();
    }

    // ------------------------------------------------------------------ #4 follow-ups for the web (showcase #9)

    [Fact]
    public void A_follow_up_is_rewritten_from_the_earlier_questions_only()
    {
        var earlier = new List<string> { "Tell me about flight disruptions today across the U.S." };
        PulseFanOut.LooksLikeFollowUp("and what about Denver?", earlier.Count).Should().BeTrue();
        var prompt = PulseFanOut.StandalonePrompt("and what about Denver?", earlier);
        prompt.Should().Contain("Tell me about flight disruptions today across the U.S.").And.Contain("and what about Denver?");
        PulseFanOut.CleanStandalone("Flight disruptions today in Denver", "and what about Denver?", earlier).Should().Be("Flight disruptions today in Denver");
        PulseFanOut.CleanStandalone("\"Question: What are flight disruptions in Denver today?\"", "and what about Denver?", earlier).Should().Be("What are flight disruptions in Denver today?");
    }

    [Fact]
    public void A_rewrite_that_carries_a_figure_is_never_sent()
    {
        var earlier = new List<string> { "Tell me about flight disruptions today across the U.S." };
        // 90 came from the company's answer, not from anything the person asked
        PulseFanOut.CleanStandalone("Denver flight disruptions compared with our 90 disruptions", "and what about Denver?", earlier).Should().Be("and what about Denver?");
        PulseFanOut.CleanStandalone("", "and what about Denver?", earlier).Should().Be("and what about Denver?");
    }

    // ------------------------------------------------------------------ #5 general requests (showcase #8)

    [Fact]
    public void A_creative_request_is_answered_plainly_without_sources()
    {
        const string q = "Suggest a fun name for our team offsite";
        PulseFanOut.IsGeneral(q).Should().BeTrue();
        var d = PulseFanOut.Decide(q, new[] { PulseSupervisor.Enterprise }, hasProduct: false, null, new DateTime(2026, 12, 5), webAllowed: true, appsConnected: false);
        d.Targets.Should().Equal(PulseSupervisor.General);
        d.Skipped.Should().BeEmpty("nothing was skipped: no chips for a creative answer");
        var routed = PulseFanOut.Decide(q, new[] { PulseSupervisor.General }, hasProduct: false, null, new DateTime(2026, 12, 5), webAllowed: true, appsConnected: false);
        routed.Targets.Should().Equal(PulseSupervisor.General);
    }

    [Fact]
    public void Data_and_document_requests_are_not_general()
    {
        PulseFanOut.IsGeneral("Suggest which airports had the most cancellations").Should().BeFalse();
        PulseFanOut.IsGeneral("Write a summary of the delay handling runbook").Should().BeFalse();
        PulseFanOut.IsGeneral("What does our delay handling runbook say about ground stops?").Should().BeFalse();
        // the supervisor's "general" yields when the question asks for a document
        var d = PulseFanOut.Decide("Draft a reply based on the hangar lease notes file", new[] { PulseSupervisor.General }, false, null, new DateTime(2026, 12, 5), true, false);
        d.Targets.Should().NotContain(PulseSupervisor.General).And.Contain(PulseSupervisor.Enterprise);
    }

    // ------------------------------------------------------------------ #6 a locked product (showcase #16) and DecisionIQ (#6)

    [Fact]
    public void A_data_question_whose_only_product_is_locked_is_recognised()
    {
        var usable = new List<(long, string)> { (231, "Acme Air Airports (QA r2) Ask about airport coverage by country and city, which airports are active") };
        var locked = new List<(long, string)> { (214, "Acme Air Operations 360 Flights with route, aircraft, delay and cancellation status; airports served and crew") };
        PulseFanOut.BestLockedProduct("Which airports had the most cancellations?", usable, locked).Should().Be(214);
        // a usable product that fits as well wins: nothing is locked away from this answer
        var both = new List<(long, string)> { (300, "Ops lite: airport cancellations by day") };
        PulseFanOut.BestLockedProduct("Which airports had the most cancellations?", both, locked).Should().BeNull();
        PulseFanOut.BestLockedProduct("Suggest a fun name for our team offsite", usable, locked).Should().BeNull();
    }

    [Fact]
    public void DecisionIQ_joins_only_for_a_plan_scenario_or_what_if()
    {
        PulseFanOut.WantsDecisions("Compare the Q4 fuel savings plan with our actual flight operations", only: false).Should().BeFalse();
        PulseFanOut.WantsDecisions("What did the disruption recovery scenario save vs the baseline?", only: false).Should().BeTrue();
        PulseFanOut.WantsDecisions("What if demand rises 10%?", only: false).Should().BeTrue();
        PulseFanOut.WantsDecisions("Why was crew 12 assigned to flight 401?", only: true).Should().BeTrue();
    }

    // ------------------------------------------------------------------ #8 headline, #9 audit, #10 wiki

    [Fact]
    public void The_combined_answer_gets_its_own_headline()
    {
        var (title, body) = PulseSupervisor.SplitTitle("TITLE: U.S. flight disruptions today\nThe web found 789 delays on Friday [Web].");
        title.Should().Be("U.S. flight disruptions today");
        body.Should().StartWith("The web found");
        PulseSupervisor.SplitTitle("No title here.").Should().Be(((string?)null, "No title here."));
    }

    [Fact]
    public void The_sources_audit_is_readable()
    {
        var route = new ConversationRoute
        {
            Targets = new() { PulseSupervisor.Web, PulseSupervisor.Product },
            Product = new RouteProduct { Id = "214", Name = "Acme Air Operations 360" },
            Skipped = new() { new RouteSkipped { Target = PulseSupervisor.Connectors, Reason = "nothing points at your email, calendar or messages" } },
            Empty = new() { PulseSupervisor.Enterprise },
        };
        var detail = SearchHub.SourcesAuditDetail(route, "Flight disruptions today");
        detail.Should().StartWith("{\"_name\":\"Flight disruptions today\"");
        detail.Should().Contain("Acme Air Operations 360 (product 214)").And.Contain("Your apps: nothing points").And.Contain("\"foundNothing\":\"Enterprise search\"");
        detail.Should().NotContain("vp_");
    }

    [Fact]
    public void Editing_a_verified_page_resets_it_to_needs_review()
    {
        var p = new WikiPageDb { Verified = true, VerifiedBy = 7, VerifiedAt = DateTime.UtcNow.AddDays(-1), ReviewBy = DateTime.UtcNow.AddMonths(6) };
        WikiService.VerificationResetOnEdit(p);
        p.Verified.Should().BeFalse();
        p.VerifiedBy.Should().BeNull();
        p.ReviewBy.Should().BeBefore(DateTime.UtcNow, "the page reads \"Due for review\"");
    }

    // ------------------------------------------------------------------ #1 documents read in full

    [Fact]
    public void A_long_document_keeps_its_opening_and_the_passages_about_the_question()
    {
        var filler = string.Join("\n", Enumerable.Range(0, 200).Select(i => $"Section {i}: routine notes about crew rest and catering."));
        var text = "Delay handling runbook\nWhat the duty manager does when a flight is delayed.\n" + filler +
                   "\nGround stops: During an FAA ground stop, hold boarding and re-check slot times every 30 minutes.\n" + filler;
        var focused = KnowledgeReader.Focus(text, new[] { "ground", "stop" }, 2000);
        focused.Length.Should().BeLessThanOrEqualTo(2000);
        focused.Should().StartWith("Delay handling runbook");
        focused.Should().Contain("During an FAA ground stop, hold boarding and re-check slot times every 30 minutes.");
        KnowledgeReader.Focus("Hangar 3 lease renews April 30 at $412,000.", new[] { "hangar" }, 6000).Should().Be("Hangar 3 lease renews April 30 at $412,000.");
    }
}
