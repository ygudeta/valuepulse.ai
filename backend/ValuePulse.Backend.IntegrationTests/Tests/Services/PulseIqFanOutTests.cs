using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Connectors;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.Connectors.VectorDB;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// PulseIQ's fan-out: which sources answer a question (time-aware: data that doesn't reach today is never presented as
/// today's), the order of the answer's sections, the skipped-source chips, and per-person access for every source type
/// (data products, wiki, WorkIQ files, dashboards / KPIs / products in search, connected apps). Pure rules and in-memory
/// databases; no services.
/// </summary>
public class PulseIqFanOutTests
{
    private static readonly DateTime Today = new(2026, 12, 5);
    private static PulseFanOut.Coverage Until(int y, int m, int d) => new() { Until = new DateTime(y, m, d), Column = "flight_date" };

    // ------------------------------------------------------------------ Fix 1: time-aware routing

    [Fact]
    public void Disruptions_today_across_the_US_asks_the_web_first_and_keeps_stale_product_data_as_context()
    {
        const string q = "Hey, uh, can you tell me about flight disruptions today across U.S.?";
        var s = PulseFanOut.Read(q);
        s.TimeBound.Should().BeTrue();
        s.RealWorld.Should().BeTrue();
        s.CompanyScoped.Should().BeFalse("\"U.S.\" is the country, not \"us\" the company");

        // the supervisor picked only the product (what happened in the repro)
        var d = PulseFanOut.Decide(q, new[] { PulseSupervisor.Product }, hasProduct: true, Until(2025, 3, 31), Today, webAllowed: true, appsConnected: false);
        d.OutOfCoverage.Should().BeTrue();
        d.WebFirst.Should().BeTrue();
        d.Targets.Should().Contain(new[] { PulseSupervisor.Web, PulseSupervisor.Product });
        d.Targets[0].Should().Be(PulseSupervisor.Web);
    }

    [Fact]
    public void Unknown_coverage_counts_as_not_covering_today()
    {
        var d = PulseFanOut.Decide("how many of our flights are delayed right now?", new[] { PulseSupervisor.Product }, true, null, Today, true, false);
        d.OutOfCoverage.Should().BeTrue();
        d.Targets.Should().Contain(PulseSupervisor.Web).And.Contain(PulseSupervisor.Product);
        d.WebFirst.Should().BeFalse("it is about our flights, so company data leads");
    }

    [Fact]
    public void Data_that_reaches_today_answers_a_company_question_about_today_without_the_web()
    {
        var d = PulseFanOut.Decide("how many of our flights were cancelled today?", new[] { PulseSupervisor.Product }, true, Until(2026, 12, 5), Today, true, false);
        d.OutOfCoverage.Should().BeFalse();
        d.Targets.Should().NotContain(PulseSupervisor.Web);
        d.Skipped.Should().Contain(x => x.Target == PulseSupervisor.Web);
    }

    [Fact]
    public void A_question_about_our_own_history_never_goes_to_the_web()
    {
        var d = PulseFanOut.Decide("what was our on-time rate by month in 2024?", new[] { PulseSupervisor.Product }, true, Until(2025, 3, 31), Today, true, false);
        d.Targets.Should().NotContain(PulseSupervisor.Web);
        d.Skipped.Single(x => x.Target == PulseSupervisor.Web).Reason.Should().Contain("company");
    }

    [Fact]
    public void An_at_mentioned_product_answers_alone_even_about_today()
    {
        var d = PulseFanOut.Decide("disruptions today?", new[] { PulseSupervisor.Product }, true, Until(2025, 3, 31), Today, true, true, pinnedProduct: true);
        d.Targets.Should().Equal(PulseSupervisor.Product);
        d.OutOfCoverage.Should().BeTrue("the answer still says its data doesn't reach today");
        PulseFanOut.CoverageNote("US Airline Operations 360", Until(2025, 3, 31), Today, true)
            .Should().StartWith("Your company data (US Airline Operations 360) runs to 31 Mar 2025, so it can't show today.");
    }

    [Fact]
    public void No_coverage_note_when_the_data_reaches_today_or_the_question_is_not_about_now()
    {
        PulseFanOut.CoverageNote("X", Until(2026, 12, 5), Today, true).Should().BeNull();
        PulseFanOut.CoverageNote("X", Until(2020, 1, 1), Today, false).Should().BeNull();
        PulseFanOut.CoverageNote("X", null, Today, true).Should().Contain("couldn't tell how recent");
    }

    [Fact]
    public void Without_web_permission_the_web_is_never_asked_or_offered()
    {
        var d = PulseFanOut.Decide("flight disruptions today across the U.S.", new[] { PulseSupervisor.Product, PulseSupervisor.Web }, true, null, Today, webAllowed: false, appsConnected: false);
        d.Targets.Should().NotContain(PulseSupervisor.Web);
        d.Skipped.Should().NotContain(x => x.Target == PulseSupervisor.Web);
    }

    // ------------------------------------------------------------------ fan-out gate

    [Fact]
    public void Follow_ups_and_small_talk_keep_the_supervisors_route()
    {
        PulseFanOut.LooksLikeFollowUp("by month", 1).Should().BeTrue();
        PulseFanOut.LooksLikeFollowUp("by month", 0).Should().BeFalse();
        var d = PulseFanOut.Decide("by month", new[] { PulseSupervisor.Product }, true, null, Today, true, true, followUp: true);
        d.Targets.Should().Equal(PulseSupervisor.Product);
        d.Skipped.Should().BeEmpty();
        PulseFanOut.Decide("thanks!", new[] { PulseSupervisor.Enterprise }, false, null, Today, true, true).Targets.Should().Equal(PulseSupervisor.Enterprise);
    }

    [Fact]
    public void Apps_are_asked_only_when_the_question_points_at_mail_meetings_or_messages()
    {
        var withMail = PulseFanOut.Decide("did anyone email me about our cancellations policy?", new[] { PulseSupervisor.Enterprise }, false, null, Today, true, appsConnected: true);
        withMail.Targets.Should().Contain(PulseSupervisor.Connectors).And.Contain(PulseSupervisor.Enterprise);
        var plain = PulseFanOut.Decide("what is our cancellation rate by airport?", new[] { PulseSupervisor.Product }, true, null, Today, true, appsConnected: true);
        plain.Targets.Should().NotContain(PulseSupervisor.Connectors);
        plain.Skipped.Should().Contain(x => x.Target == PulseSupervisor.Connectors);
        // nobody's apps are mentioned when none are connected
        PulseFanOut.Decide("what is our cancellation rate by airport?", new[] { PulseSupervisor.Product }, true, null, Today, true, appsConnected: false)
            .Skipped.Should().NotContain(x => x.Target == PulseSupervisor.Connectors);
    }

    [Fact]
    public void Company_files_and_wiki_join_questions_about_documents_plans_or_now_and_are_offered_otherwise()
    {
        PulseFanOut.Decide("what does our disruption playbook say about cancellations?", new[] { PulseSupervisor.Product }, true, null, Today, true, false)
            .Targets.Should().Equal(PulseSupervisor.Product, PulseSupervisor.Enterprise);
        PulseFanOut.Decide("flight disruptions today across the U.S.", new[] { PulseSupervisor.Product }, true, null, Today, true, false)
            .Targets.Should().Contain(PulseSupervisor.Enterprise);
        // a plain metric question stays a data answer; the files section is one click away
        var plain = PulseFanOut.Decide("what is our cancellation rate by airport?", new[] { PulseSupervisor.Product }, true, null, Today, true, false);
        plain.Targets.Should().Equal(PulseSupervisor.Product);
        plain.Skipped.Select(x => x.Target).Should().Contain(new[] { PulseSupervisor.Enterprise, PulseSupervisor.Web });
    }

    [Fact]
    public void A_skipped_source_chip_asks_only_that_source_with_the_original_question()
    {
        var prompt = PulseFanOut.RerunPrompt(PulseSupervisor.Web, "what is our cancellation rate by airport?");
        prompt.Should().Be("Also search the web: what is our cancellation rate by airport?");
        PulseFanOut.ParseRerun(prompt).Should().Be((PulseSupervisor.Web, "what is our cancellation rate by airport?"));
        PulseFanOut.ParseRerun(PulseFanOut.RerunPrompt(PulseSupervisor.Enterprise, "q?"))!.Value.Target.Should().Be(PulseSupervisor.Enterprise);
        PulseFanOut.ParseRerun("what is our cancellation rate?").Should().BeNull();
    }

    // ------------------------------------------------------------------ section order

    [Fact]
    public void Sections_read_data_then_files_then_web_and_empty_ones_are_left_out()
    {
        PulseFanOut.Sections(new[] { (PulseSupervisor.Web, true), (PulseSupervisor.Enterprise, true), (PulseSupervisor.Product, true) }, webFirst: false)
            .Should().Equal(PulseFanOut.DataSection, PulseFanOut.KnowledgeSection, PulseFanOut.WebSection);
        PulseFanOut.Sections(new[] { (PulseSupervisor.Web, true), (PulseSupervisor.Enterprise, false), (PulseSupervisor.Product, true) }, webFirst: false)
            .Should().Equal(PulseFanOut.DataSection, PulseFanOut.WebSection);
        PulseFanOut.Sections(new[] { (PulseSupervisor.Connectors, true), (PulseSupervisor.Enterprise, true) }, false)
            .Should().Equal(PulseFanOut.KnowledgeSection);
        PulseFanOut.Order(new[] { PulseSupervisor.Connectors, PulseSupervisor.Web, PulseSupervisor.Enterprise, PulseSupervisor.Product, PulseSupervisor.Decisions }, false)
            .Should().Equal(PulseSupervisor.Decisions, PulseSupervisor.Product, PulseSupervisor.Enterprise, PulseSupervisor.Connectors, PulseSupervisor.Web);
    }

    [Fact]
    public void A_question_about_the_world_now_puts_the_web_section_first()
    {
        PulseFanOut.Sections(new[] { (PulseSupervisor.Product, true), (PulseSupervisor.Enterprise, true), (PulseSupervisor.Web, true) }, webFirst: true)
            .Should().Equal(PulseFanOut.WebSection, PulseFanOut.DataSection, PulseFanOut.KnowledgeSection);
    }

    // ------------------------------------------------------------------ access per source type

    [Fact]
    public async Task Data_products_the_person_cannot_use_are_never_offered_to_the_router()
    {
        var products = new[] { (Id: 1L, Name: "Open 360"), (Id: 2L, Name: "Secret 360"), (Id: 3L, Name: "Granted 360") };
        var allowed = new HashSet<long> { 1, 3 };
        var asked = new List<long>();
        var usable = await PulseSupervisor.OnlyUsableAsync(products, p => p.Id, id => { asked.Add(id); return Task.FromResult(allowed.Contains(id)); }, 60);
        usable.Select(p => p.Name).Should().Equal("Open 360", "Granted 360");
        asked.Should().Equal(1, 2, 3); // checked before anything is retrieved
    }

    [Fact]
    public void The_out_of_coverage_product_note_names_the_data_range_and_asks_for_all_dates()
    {
        // "and what about Denver?" after a question about today: the whole recorded period, not just its last day
        var note = PulseFanOut.ProductNoteOutOfCoverageFor(new PulseFanOut.Coverage { From = new DateTime(2026, 9, 1), Until = new DateTime(2026, 9, 7) });
        note.Should().Contain("Sep 1–7, 2026").And.Contain("Use all dates in the data, Sep 1–7, 2026, unless the question names a date")
            .And.Contain("don't pick only the latest recorded day").And.Contain("never call a recorded day \"today\"");
        PulseFanOut.ProductNoteOutOfCoverageFor(new PulseFanOut.Coverage { Until = new DateTime(2026, 9, 7) }).Should().Contain("up to Sep 7, 2026");
        PulseFanOut.ProductNoteOutOfCoverageFor(null).Should().Be(PulseFanOut.ProductNoteOutOfCoverage);
        PulseFanOut.ProductNoteOutOfCoverage.Should().Contain("Use all dates in the data unless the question names a date");
        PulseFanOut.CoverageRange(new DateTime(2026, 8, 28), new DateTime(2026, 9, 7)).Should().Be("Aug 28 – Sep 7, 2026");
        PulseFanOut.CoverageRange(new DateTime(2025, 12, 1), new DateTime(2026, 1, 5)).Should().Be("Dec 1, 2025 – Jan 5, 2026");
    }

    [Fact]
    public void A_pending_request_says_who_it_is_waiting_for_instead_of_offering_another()
    {
        var waiting = SearchHub.NoAccessHtml(42, "US Airline Operations 360", "Data Owner");
        waiting.Should().Contain("Your access request is waiting for Data Owner").And.Contain("href=\"/access/requests\"").And.Contain("View my requests")
            .And.NotContain("Request data access").And.NotContain("?new=42");
        SearchHub.NoAccessHtml(42, "X", "").Should().Contain("waiting for the data product's owner");
    }

    [Fact]
    public void A_product_the_person_cannot_find_is_never_named_in_the_no_access_state()
    {
        var hidden = SearchHub.NoAccessHtml(null, null);
        hidden.Should().Contain("Some company data isn't available to you").And.NotContain("Request data access");
        var findable = SearchHub.NoAccessHtml(42, "US Airline Operations 360");
        findable.Should().Contain("You don't have access to US Airline Operations 360").And.Contain("/access/requests?new=42").And.Contain("Request data access");
    }

    [Fact]
    public async Task Restricted_wiki_spaces_and_their_pages_are_visible_only_to_members()
    {
        await using var db = NewDb();
        db.WikiSpaces.AddRange(
            new WikiSpaceDb { Id = 10, CompanyId = Co, Name = "Ops handbook", Visibility = "company", OwnerUserId = Owner },
            new WikiSpaceDb { Id = 11, CompanyId = Co, Name = "Board room", Visibility = "restricted", OwnerUserId = Owner });
        db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = 11, UserId = Member, Role = "viewer" });
        db.WikiPages.AddRange(
            new WikiPageDb { Id = 100, SpaceId = 10, Title = "Disruption playbook", OwnerUserId = Owner },
            new WikiPageDb { Id = 101, SpaceId = 11, Title = "Merger notes", OwnerUserId = Owner });
        await db.SaveChangesAsync();

        var outsider = new WikiService(db, null!, NullLogger<WikiService>.Instance);
        (await outsider.SpacesAsync(Co, Outsider, false, default)).Select(s => s.Name).Should().Equal("Ops handbook");
        (await outsider.VisiblePagesAsync(Co, Outsider, new long[] { 100, 101 }, default)).Should().BeEquivalentTo(new[] { 100L });

        var member = new WikiService(db, null!, NullLogger<WikiService>.Instance);
        (await member.SpacesAsync(Co, Member, false, default)).Select(s => s.Name).Should().BeEquivalentTo("Ops handbook", "Board room");
        (await member.VisiblePagesAsync(Co, Member, new long[] { 100, 101 }, default)).Should().BeEquivalentTo(new[] { 100L, 101L });
    }

    [Fact]
    public void WorkIQ_file_passages_are_kept_only_for_files_shared_with_the_person()
    {
        var mine = Guid.NewGuid();
        var notShared = Guid.NewGuid();
        var docs = new List<UniversalSearchDocument>
        {
            File(mine, "a"), File(mine, "b"), File(notShared, "c"),
            new() { Id = "Dashboard/1", Type = "Dashboard", Name = "not a file" },
        };
        var kept = InternalSearchService.KeepOpenableFiles(docs, new HashSet<Guid> { mine }, passagesPerFile: 1);
        kept.Select(d => d.Name).Should().Equal("a", "not a file");
    }

    [Fact]
    public async Task Dashboards_KPIs_queries_and_tables_in_search_follow_their_grants()
    {
        var docs = new List<UniversalSearchDocument>
        {
            new() { Id = "Dashboard/7", Type = "Dashboard", Name = "Ops board" },
            new() { Id = "Dashboard/8", Type = "Dashboard", Name = "Exec board" },
            new() { Id = "Widget/8/w1", Type = "Widget", Name = "Exec widget" },
            new() { Id = "Product/5", Type = "Product", Name = "Airline 360" },
            new() { Id = "Query/9", Type = "Query", Name = "Saved query" },
            new() { Id = "Table/x", Type = "Table", Name = "flight", Route = "/repository/abc" },
            new() { Id = "Table/y", Type = "Table", Name = "payroll", Route = "/repository/def" },
            new() { Id = "wiki", Type = "Wiki", Name = "Page" },
        };
        var grants = new HashSet<(string Kind, string Id)> { (ResourceGrantKinds.BiBoard, "7"), (ResourceGrantKinds.Product, "5") };
        var asked = new List<(string Kind, string Key)>();
        var kept = await InternalSearchService.FilterGovernedAsync(docs, signedIn: true,
            (kind, ids, key) => { asked.Add((kind, key)); return Task.FromResult(ids.Where(id => grants.Contains((kind, id))).ToHashSet()); },
            t => Task.FromResult(t == "abc"));
        asked.Should().Contain((ResourceGrantKinds.BiBoard, "biBoardDetailsRead")).And.Contain((ResourceGrantKinds.Product, "productsList"));
        kept.Select(d => d.Name).Should().Equal("Ops board", "Airline 360", "flight", "Page");

        // signed out: nothing governed
        (await InternalSearchService.FilterGovernedAsync(docs, false, (_, _, _) => Task.FromResult(new HashSet<string>()), _ => Task.FromResult(true)))
            .Select(d => d.Name).Should().Equal("Page");
    }

    [Fact]
    public async Task Connected_apps_are_only_the_persons_own()
    {
        await using var db = NewDb();
        db.UserConnectors.AddRange(
            new UserConnectorDB { CompanyId = Co, UserId = Member, Provider = "gmail", Name = "Gmail", Status = "connected" },
            new UserConnectorDB { CompanyId = Co, UserId = Outsider, Provider = "gmail", Name = "Someone else's Gmail", Status = "connected" });
        await db.SaveChangesAsync();
        var svc = new ConnectorService(db, new ConfigurationBuilder().Build(), new EphemeralDataProtectionProvider(), NullLogger<ConnectorService>.Instance);
        (await svc.MineAsync(Co, Member, default)).Select(c => c.Name).Should().Equal("Gmail");
    }

    // ------------------------------------------------------------------ helpers

    private const long Co = 1, Owner = 1, Member = 2, Outsider = 3;

    private static UniversalSearchDocument File(Guid id, string name) =>
        new() { Id = $"File/{id}/{name}", Type = "Document", Name = name, AdditionalPayload = new() { ["workiq_file_id"] = id.ToString() } };

    private static AppDbContext NewDb()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        foreach (var (id, name) in new[] { (Owner, "Owner"), (Member, "Member"), (Outsider, "Outsider") })
            db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = name, Email = $"{name.ToLower()}@example.test", Status = "active" });
        db.SaveChanges();
        return db;
    }
}
