using FluentAssertions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Connectors;
using ValuePulse.Backend.Models.API.Threads;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// PulseIQ round 3: the web gets a public question (never "our", never a company figure), a locked product is found
/// through its business concepts, source citations become pills, skip reasons and audit lines are true, document
/// answers keep only relevant documents and show only the ones they used, and smaller fixes (stale access email,
/// web search tool per model, KPI percentages, transient retries).
/// </summary>
public class PulseIqRound3Tests
{
    private const string OnTime = "Is our on-time rate better than the U.S. average?";

    // ------------------------------------------------------------------ #7 the web's question

    [Fact]
    public void The_web_question_drops_our_and_keeps_a_public_benchmark()
    {
        PulseFanOut.NeedsWebRewrite(OnTime).Should().BeTrue();
        PulseFanOut.NeedsWebRewrite("Tell me about flight disruptions today across the U.S.").Should().BeFalse();

        PulseFanOut.CleanWebQuestion("U.S. airline on-time arrival rate, latest month (BTS)", OnTime)
            .Should().Be("U.S. airline on-time arrival rate, latest month (BTS)");
        // a year is fine; the model's quotes and prefix are removed
        PulseFanOut.CleanWebQuestion("Question: \"U.S. airline on-time rate 2026 (BTS)\"", OnTime).Should().Be("U.S. airline on-time rate 2026 (BTS)");
    }

    [Fact]
    public void A_rewrite_that_still_says_our_or_carries_a_company_figure_falls_back_to_the_stripped_question()
    {
        var withOur = PulseFanOut.CleanWebQuestion("How does our on-time rate compare with the U.S. average?", OnTime);
        withOur.Should().NotMatchRegex(@"(?i)\bour\b");
        var withFigure = PulseFanOut.CleanWebQuestion("Is an 80.5% on-time rate above the U.S. average?", OnTime);
        withFigure.Should().NotContain("80.5");
        withFigure.Should().NotMatchRegex(@"(?i)\b(our|we|us)\b");

        PulseFanOut.StripCompany(OnTime).Should().Be("Is the on-time rate better than the U.S. average?");
        PulseFanOut.StripCompany("How do we compare with the industry?").Should().NotMatchRegex(@"(?i)\bwe\b");
    }

    [Fact]
    public void The_product_is_told_the_web_supplies_outside_benchmarks()
    {
        PulseFanOut.ProductNoteWithWeb.Should().Contain("web").And.Contain("benchmark");
    }

    // ------------------------------------------------------------------ #16 a locked product found through its concepts

    [Fact]
    public void A_locked_product_matches_through_its_business_concepts()
    {
        const string q = "Which airports had the most cancellations?";
        var description = "Acme Air Operations 360 Unifies flights, aircraft, airports and crew members to monitor airline operations";
        // the description alone shares only "airports" with the question
        PulseFanOut.MatchScore(q, description).Should().Be(1);
        var withConcepts = description + " Flight [\"cancelled\",\"delay\"] Operations with route, aircraft, delay and cancellation status. Disruptions";
        PulseFanOut.MatchScore(q, withConcepts).Should().Be(2);
        PulseFanOut.MinMatch(q).Should().Be(2);

        var usable = new List<(long, string)>();
        var locked = new List<(long, string)> { (304, withConcepts), (305, "Acme Air Airports (QA r2) airport coverage by country and city") };
        PulseFanOut.BestLockedProduct(q, usable, locked).Should().Be(304);
        // a question about something no product covers: no note
        PulseFanOut.BestLockedProduct("When does the Hangar 3 lease renew?", usable, locked).Should().BeNull();
    }

    // ------------------------------------------------------------------ #8 skip reasons and audit lines

    [Fact]
    public void The_product_skip_reason_is_true_to_the_person()
    {
        var lease = PulseFanOut.Read("When does the Hangar 3 lease renew?");
        PulseFanOut.ProductSkipReason(lease, 0).Should().Be("no data product you can use covers this");
        PulseFanOut.ProductSkipReason(lease, 3).Should().Contain("documents or files");
        PulseFanOut.ProductSkipReason(PulseFanOut.Read("Which crew are on reserve?"), 3).Should().Be("none of the data products you can use covers this");

        var d = PulseFanOut.Decide("When does the Hangar 3 lease renew?", new[] { PulseSupervisor.Enterprise }, false, null, new DateTime(2026, 12, 5), true, false, usableProducts: 2);
        d.Skipped.Single(s => s.Target == PulseSupervisor.Product).Reason.Should().NotBe("no data product you can use covers this");
    }

    [Fact]
    public void The_audit_never_writes_an_empty_product()
    {
        var route = new ConversationRoute
        {
            Targets = new() { PulseSupervisor.Enterprise },
            Skipped = new() { new RouteSkipped { Target = PulseSupervisor.Product, Reason = "none of the data products you can use covers this" } },
        };
        var detail = SearchHub.SourcesAuditDetail(route, "Hangar 3 lease renewal date");
        detail.Should().NotContain("(product )").And.Contain("Data product: none of the data products");
    }

    // ------------------------------------------------------------------ #7 source pills

    [Fact]
    public void Citations_become_source_pills()
    {
        var labels = new Dictionary<string, string> { ["Acme Air Operations 360"] = PulseSupervisor.Product, ["Web"] = PulseSupervisor.Web };
        var md = "Our rate is 80.5% [Acme Air Operations 360]. BTS reports 76.2% for August [Web] [Web]. See [this page](https://x.test).";
        var outText = PulseFanOut.SourcePills(md, labels);
        outText.Should().Contain("[Acme Air Operations 360](#source=product)");
        outText.Should().Contain("[Web](#source=web)");
        outText.Should().NotContain("[Web](#source=web) [Web](#source=web)");
        outText.Should().Contain("[this page](https://x.test)");
        // an unknown bracket stays as written
        PulseFanOut.SourcePills("a [note]", labels).Should().Be("a [note]");
    }

    // ------------------------------------------------------------------ #5 / #6 document answers

    [Fact]
    public void Only_documents_about_the_question_are_read()
    {
        var terms = InternalSearchService.SearchTerms("Compare the Q4 fuel savings plan with our actual flight operations");
        var docs = new List<KnowledgeDoc>
        {
            new("Q4 Fuel Savings Plan.docx", "Document", "/workiq/file/1", "Fuel savings plan for Q4: single-engine taxi, lighter catering, tankering. Finance reviews the fuel plan Monday.", false, "document"),
            new("Q1 Fare Strategy.docx", "Document", "/workiq/file/2", "BOS-ORD fares for Q1. The plan raises fares on the route.", false, "document"),
        };
        KnowledgeReader.Relevant(docs, terms).Select(d => d.Title).Should().Equal("Q4 Fuel Savings Plan.docx");
    }

    [Fact]
    public void A_document_answer_shows_only_the_documents_it_used_as_compact_sources()
    {
        var docs = new List<KnowledgeDoc>
        {
            new("Delay handling runbook", "Wiki page", "/workiq/wiki/page/7", "During an FAA ground stop, hold boarding.", true, "wiki"),
            new("Operations Handbook", "Wiki page", "/workiq/wiki/page/3", "Runbooks and contacts.", false, "wiki"),
        };
        var html = EverythingRenderer.RenderSources(docs, "The Delay handling runbook says: \"hold boarding\" (Delay handling runbook).");
        html.Should().Contain("data-answer-sources").And.Contain("/workiq/wiki/page/7").And.Contain("data-source-ref=\"1\"");
        html.Should().NotContain("Operations Handbook").And.NotContain("results for");
        // no document named: all that were read
        EverythingRenderer.Cited(docs, "Hold boarding during a ground stop.").Should().HaveCount(2);
    }

    // ------------------------------------------------------------------ #9 / #10 smaller fixes

    [Fact]
    public void An_access_approved_email_is_outdated_once_the_access_ended()
    {
        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Fleet 360" };
        AttentionService.IsOutdatedApproval("Access approved: Acme Air Operations 360", live).Should().BeTrue();
        AttentionService.IsOutdatedApproval("Access approved: Fleet 360", live).Should().BeFalse();
        AttentionService.IsOutdatedApproval("Can we meet about the budget?", live).Should().BeFalse();
    }

    [Fact]
    public void The_dynamic_web_search_tool_is_only_used_on_models_that_support_it()
    {
        ClaudeWebSearch.SupportsDynamicFiltering("claude-haiku-5-5").Should().BeFalse();
        ClaudeWebSearch.SupportsDynamicFiltering("claude-sonnet-4-5-20250929").Should().BeFalse();
        ClaudeWebSearch.SupportsDynamicFiltering("claude-sonnet-4-6").Should().BeTrue();
        ClaudeWebSearch.SupportsDynamicFiltering("claude-opus-5-5").Should().BeTrue();
        ClaudeWebSearch.SupportsDynamicFiltering("claude-sonnet-5").Should().BeTrue();
        ClaudeWebSearch.SupportsDynamicFiltering("claude-fable-5-2").Should().BeTrue();
    }

    [Fact]
    public void A_rate_KPI_reads_as_a_percentage()
    {
        AgentResponseMapper.KpiValue("0.805", "percent").Should().Be("80.5%");
        AgentResponseMapper.KpiValue("80.5", "percent100").Should().Be("80.5%");
        AgentResponseMapper.KpiValue("1234", "number").Should().BeNull();
    }

    [Fact]
    public void A_dropped_connection_is_retried_once()
    {
        PulseSupervisor.IsTransient(new HttpRequestException("send", new IOException("Connection reset by peer"))).Should().BeTrue();
        PulseSupervisor.IsTransient(new InvalidOperationException("bad request")).Should().BeFalse();
    }
}
