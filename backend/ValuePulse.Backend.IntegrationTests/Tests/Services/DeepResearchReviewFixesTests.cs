using System.Security.Claims;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using static ValuePulse.Backend.API.Hubs.ChatResearchService;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Deep research (A33) review fixes: document and meeting passages pass the same access check as opening them, a timed-out
/// step's work is cancelled, an expired plan is swept on read, warehouse figures count only as labelled statistics, the
/// Next steps section is always there, and a preferred source is named only among steps that count the same thing.
/// In-memory database; no external services.
/// </summary>
public class DeepResearchReviewFixesTests
{
    private const long Company = 3301, Owner = 3302, Bea = 3313;
    private static readonly Guid MeetingWithoutBea = Guid.NewGuid(), MeetingWithBea = Guid.NewGuid();
    private static readonly Guid PrivateRecording = Guid.NewGuid(), InvitedRecording = Guid.NewGuid();
    private static readonly Guid OwnersFile = Guid.NewGuid(), BeasFile = Guid.NewGuid();

    private static AppDbContext World()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("deep-research-review-" + Guid.NewGuid()).Options);
        db.Users.Add(new UserDB { Id = Owner, CompanyId = Company, Name = "Olive Owner", Email = "olive@factory-test.local", Kind = "person", Status = "active" });
        db.Users.Add(new UserDB { Id = Bea, CompanyId = Company, Name = "Bea Business", Email = "bea@factory-test.local", Kind = "person", Status = "active" });
        db.CollabMeetings.Add(new CollabMeetingDb { Id = MeetingWithoutBea, CompanyId = Company, OrganizerUserId = Owner, Title = "factory-test board prep", Room = "r1", Uid = "u1", StartsAt = DateTime.UtcNow.AddDays(-1), EndsAt = DateTime.UtcNow.AddDays(-1).AddHours(1) });
        db.CollabMeetings.Add(new CollabMeetingDb
        {
            Id = MeetingWithBea, CompanyId = Company, OrganizerUserId = Owner, Title = "factory-test weekly review", Room = "r2", Uid = "u2",
            StartsAt = DateTime.UtcNow.AddDays(-2), EndsAt = DateTime.UtcNow.AddDays(-2).AddHours(1),
            Attendees = new() { new CollabAttendee { Email = "bea@factory-test.local" } },
        });
        db.CollabRecordings.Add(new CollabRecordingDb { Id = PrivateRecording, CompanyId = Company, UserId = Owner, MeetingId = MeetingWithoutBea, Title = "factory-test board prep", StartedAt = DateTime.UtcNow.AddDays(-1), Visibility = "private", Status = "ready" });
        db.CollabRecordings.Add(new CollabRecordingDb { Id = InvitedRecording, CompanyId = Company, UserId = Owner, MeetingId = MeetingWithBea, Title = "factory-test weekly review", StartedAt = DateTime.UtcNow.AddDays(-2), Visibility = "private", Status = "ready" });
        db.WorkIqFiles.Add(new WorkIqFileDb { Id = OwnersFile, CompanyId = Company, OwnerUserId = Owner, Name = "factory-test salary review", Kind = "doc", StorageKey = "k1", StorageProvider = "local", Version = 1 });
        db.WorkIqFiles.Add(new WorkIqFileDb { Id = BeasFile, CompanyId = Company, OwnerUserId = Bea, Name = "factory-test review notes", Kind = "doc", StorageKey = "k2", StorageProvider = "local", Version = 1 });
        db.SaveChanges();
        return db;
    }

    private static ClaimsPrincipal Person(params string[] scopes) =>
        new(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test"));

    /// <summary>The same checks ChatResearchService wires: WorkIQ file visibility and CollabIQ recording access (throws when not allowed).</summary>
    private static Func<ResearchPassage, Task<bool>> CanSee(AppDbContext db, long user, ClaimsPrincipal principal)
    {
        var files = new WorkIqService(db, null!, null!, null!);
        var recordings = new CollabRecordingService(db, files, null!, new ConfigurationBuilder().Build(), NullLogger<CollabRecordingService>.Instance);
        return async p =>
        {
            try
            {
                return await DeepResearchPassageAccess.CanSeeAsync(p, principal,
                    async f => (await files.VisibleAsync(Company, user, new[] { f }, default)).Contains(f),
                    _ => Task.FromResult(false),
                    async r => { await recordings.VisibleAsync(Company, user, r, default); return true; });
            }
            catch (CollabException) { return false; }
        };
    }

    private static List<ResearchPassage> Docs() => new()
    {
        new() { Kind = "document", Name = "factory-test salary review", Text = "Salaries rose 9% for the board.", SourceId = $"file:{OwnersFile}" },
        new() { Kind = "document", Name = "factory-test review notes", Text = "Appearances fell after the merger.", SourceId = $"file:{BeasFile}" },
        new() { Kind = "document", Name = "a passage of unknown origin", Text = "Unknown origin text.", SourceId = null },
    };

    private static List<ResearchPassage> Meetings() => new()
    {
        new() { Kind = "meeting", Name = "factory-test board prep", Text = "The board discussed layoffs.", SourceId = $"meeting:{PrivateRecording}" },
        new() { Kind = "meeting", Name = "factory-test weekly review", Text = "Appearances fell in Q3.", SourceId = $"meeting:{InvitedRecording}" },
    };

    private static ResearchStep FilesStep() => new() { Title = "Documents", Question = "why appearances fell", Source = new ResearchSource { Kind = ResearchSource.Files } };

    [Fact]
    public async Task AMeetingOrDocumentThePersonIsNotOnNeverReachesTheStepResults()
    {
        using var db = World();
        var found = await DeepResearchSources.FilesAsync(FilesStep(), 2, _ => Task.FromResult(Docs()), _ => Task.FromResult(Meetings()),
            CanSee(db, Bea, Person("workiq:workiqAccess", "collabiq:collabAccess")));

        found.Select(p => p.Name).Should().BeEquivalentTo("factory-test review notes", "factory-test weekly review");
        // citations resolve only to these ids, so the others can never be cited in the report or the saved document
        found.Select(p => p.Id).Should().Equal("S2.1", "S2.2");
        string.Join(" ", found.Select(p => p.Text)).Should().NotContain("Salaries").And.NotContain("layoffs").And.NotContain("Unknown origin");
    }

    [Fact]
    public async Task TheOwnerSeesTheirOwnFileAndMeeting()
    {
        using var db = World();
        var found = await DeepResearchSources.FilesAsync(FilesStep(), 1, _ => Task.FromResult(Docs()), _ => Task.FromResult(Meetings()),
            CanSee(db, Owner, Person("workiq:workiqAccess", "collabiq:collabAccess")));
        found.Select(p => p.Name).Should().Contain(new[] { "factory-test salary review", "factory-test board prep", "factory-test weekly review" });
        found.Select(p => p.Name).Should().NotContain("factory-test review notes").And.NotContain("a passage of unknown origin");
    }

    [Fact]
    public async Task ARoleWithoutTheModuleSeesNoneOfItsContent()
    {
        using var db = World();
        var noCollab = await DeepResearchSources.FilesAsync(FilesStep(), 1, _ => Task.FromResult(Docs()), _ => Task.FromResult(Meetings()),
            CanSee(db, Owner, Person("workiq:workiqAccess")));
        noCollab.Should().OnlyContain(p => p.Kind == "document");
        var noWork = await DeepResearchSources.FilesAsync(FilesStep(), 1, _ => Task.FromResult(Docs()), _ => Task.FromResult(Meetings()),
            CanSee(db, Owner, Person("collabiq:collabAccess")));
        noWork.Should().OnlyContain(p => p.Kind == "meeting");
    }

    [Fact]
    public async Task ATimedOutStepsWorkIsCancelledAndTheWaitEndsAtTheLimit()
    {
        CancellationToken seen = default;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (value, timedOut) = await ResearchLimits.RunWithTimeoutAsync(async ct =>
        {
            seen = ct;
            // work that never looks at its token still cannot hold the run
            await Task.Delay(TimeSpan.FromSeconds(10));
            return 1;
        }, TimeSpan.FromMilliseconds(100));
        sw.Stop();

        timedOut.Should().BeTrue();
        value.Should().Be(0);
        seen.IsCancellationRequested.Should().BeTrue();
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task AStepThatHonoursItsTokenStopsAndAFastStepIsKept()
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (_, timedOut) = await ResearchLimits.RunWithTimeoutAsync(async ct =>
        {
            try { await Task.Delay(TimeSpan.FromSeconds(10), ct); }
            catch (OperationCanceledException) { stopped.TrySetResult(); throw; }
            return 1;
        }, TimeSpan.FromMilliseconds(50));
        timedOut.Should().BeTrue();
        // the work itself stopped (well before its 10 seconds), not just the wait
        (await Task.WhenAny(stopped.Task, Task.Delay(TimeSpan.FromSeconds(3)))).Should().BeSameAs(stopped.Task);

        var (fast, late) = await ResearchLimits.RunWithTimeoutAsync(_ => Task.FromResult(42), TimeSpan.FromSeconds(5));
        late.Should().BeFalse();
        fast.Should().Be(42);
    }

    [Fact]
    public async Task AFaultOfTheStepItselfIsNotATimeout()
    {
        var act = () => ResearchLimits.RunWithTimeoutAsync<int>(_ => throw new InvalidOperationException("broken"), TimeSpan.FromSeconds(5));
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void AnExpiredPlanIsSweptOnReadAndTheMessageSaysToStartAgain()
    {
        var store = new DeepResearchStore();
        var old = store.Add(new ResearchPlanState { UserId = 7, SessionId = "s" });
        var fresh = store.Add(new ResearchPlanState { UserId = 7, SessionId = "s" });
        old.Created = DateTime.UtcNow - DeepResearchStore.Lifetime - TimeSpan.FromMinutes(1);

        store.Get(fresh.Id, 7).Should().BeSameAs(fresh); // a read sweeps, not only an add
        store.Count.Should().Be(1);
        store.Get(old.Id, 7).Should().BeNull();
        DeepResearchStore.ExpiredMessage.Should().Contain("expired").And.Contain("Ask the question again");
    }

    [Fact]
    public void AnExpiredApprovedPlanIsNotRun()
    {
        var store = new DeepResearchStore();
        var plan = store.Add(new ResearchPlanState { UserId = 7, SessionId = "s", Phase = ResearchPlanState.Approved });
        plan.Created = DateTime.UtcNow - DeepResearchStore.Lifetime - TimeSpan.FromMinutes(1);
        store.TakeApproved(7, "s").Should().BeNull();
        store.Count.Should().Be(0);
    }

    private const string Stats = "Computed in the warehouse over the FULL result (3 rows, no row limit): hero_count: total 750, average 250, min 3, max 387, " +
                                 "top 5 rows hold 750 (100%); avg_powers: total 27, average 9, min 4, max 12. Use these figures for totals, averages and shares; " +
                                 "never add rows up yourself. The query keeps only its top 20 rows: these totals describe those 20 rows, not everything.";

    [Theory]
    [InlineData("750", "Total heroes", true)]          // hero_count total
    [InlineData("387", "Most heroes", true)]           // hero_count max
    [InlineData("3", "Rows", true)]                    // the row count
    [InlineData("20", "Heroes", false)]                // "top 20" is words, not a statistic
    [InlineData("5", "Heroes", false)]                 // "top 5" is words, not a statistic
    [InlineData("12", "Total heroes", false)]          // a statistic of another column than the label names
    [InlineData("12", "Most powers", true)]            // the column the label names
    [InlineData("12", "Biggest number", true)]         // a label naming no column: any labelled statistic
    public void AWarehouseFigureCountsOnlyAsAStatisticOfTheColumnItNames(string value, string label, bool traceable) =>
        DeepResearchRules.Traceable(value, new List<IReadOnlyList<object?>>(), Stats, label).Should().Be(traceable);

    [Fact]
    public void TheWarehouseFiguresAreReadAsColumnStatistics()
    {
        var f = DeepResearchRules.WarehouseFigures(Stats);
        f.Should().Contain(new DeepResearchRules.WarehouseFigure("", "rows", 3));
        f.Should().Contain(new DeepResearchRules.WarehouseFigure("hero_count", "total", 750));
        f.Should().Contain(new DeepResearchRules.WarehouseFigure("avg_powers", "max", 12));
        f.Should().NotContain(x => x.Value == 20 || x.Value == 5);
    }

    [Fact]
    public void TheNextStepsSectionIsAlwaysThere()
    {
        var none = ChatResearchService.NextStepsChunk(new List<string>());
        none.Should().BeOfType<FormatMarkdownDto>().Which.Data.Should().Contain("### Next steps").And.Contain("No next steps were suggested.");
        var some = ChatResearchService.NextStepsChunk(new List<string> { "Compare 2023 with 2024", " " });
        var buttons = some.Should().BeOfType<FormatButtonsDto>().Subject;
        buttons.Title.Should().Be("Next steps");
        buttons.Data.Should().HaveCount(1);
    }

    private static ResearchStepTable Table(int number, string column, long total) => new()
    {
        Number = number, Columns = new[] { column }, Rows = new IReadOnlyList<object?>[] { new object?[] { total } },
    };

    [Fact]
    public void APreferredSourceIsNamedOnlyAmongStepsThatCountTheSameThing()
    {
        var powers = Table(1, "Total Hero Power Entries", 5825);
        var heroes = Table(3, "heroes_with_powers", 652);
        var sentence = DeepResearchFigures.TotalsSentence(new[] { powers, heroes });
        sentence.Should().NotContain("Preferred");
        sentence.Should().Contain("count different things").And.Contain("5,825").And.Contain("652");

        // the same thing counted twice still gets the rule
        DeepResearchFigures.TotalsSentence(new[] { Table(1, "superhero_count", 747), Table(3, "total_heroes", 750) })
            .Should().Contain("Preferred: step 3 (750)");
    }

    [Theory]
    [InlineData("Total Hero Power Entries", "entry")]
    [InlineData("superhero_count", "superhero")]
    [InlineData("heroes_with_publisher", "hero")]
    [InlineData("number_of_orders", "order")]
    [InlineData("n", "")]
    public void WhatAStepCountsIsTheHeadNounOfItsCountColumn(string column, string thing) =>
        DeepResearchFigures.Counts(Table(1, column, 1)).Should().Be(thing);
}
