using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>PulseIQ work questions: overdue, epics at risk, agents and cost, dates, filters in words, follow-ups and choices.</summary>
public class PulseIqWorkQuestionsTests
{
    private const long Company = 1, Owner = 10, Bea = 13, Ana1 = 14, Ana2 = 15, Relay = 20, Forge = 21;

    private sealed class SilentAudit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private sealed class NoTargets : IWorkLinkTargets
    {
        public Task<string?> VisibleNameAsync(string kind, Guid id, WorkActor actor, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private sealed class World
    {
        public readonly AppDbContext Db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public readonly WorkTrackerService Work;
        public long Project;

        public World()
        {
            void User(long id, string name, string kind = "person") =>
                Db.Users.Add(new UserDB { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@example.test", Kind = kind, Status = "active" });
            User(Owner, "Olive Owner");
            User(Bea, "Bea Business");
            User(Ana1, "Ana Analyst");
            User(Ana2, "Ana Archer");
            User(Relay, "Relay (AI agent)", "service");
            User(Forge, "Forge (AI agent)", "service");
            Db.SaveChanges();
            Work = new WorkTrackerService(Db, new SilentAudit(Db), new NoTargets());
        }

        public Task<WorkActor> As(long user, string perms = "read write") =>
            Work.ActorAsync(new ClaimsPrincipal(new ClaimsIdentity(perms.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => new Claim("scope", "work:" + p)), "test")), Company, user, false);

        public async Task<World> StartAsync()
        {
            Project = Id(await Work.CreateProjectAsync(await As(Owner, "read write admin"), new ProjectInput("Agent factory", "fac", null, null)));
            return this;
        }

        public async Task<long> ItemAsync(string title, long? assignee = null, string status = "Backlog", string type = "Task", long? epic = null, string? due = null) =>
            Id(await Work.CreateAsync(await As(Owner), new ItemInput(Project, title, Type: type, Status: status, AssigneeId: assignee, EpicId: epic, DueDate: due)));

        public async Task<WorkAnswer?> Ask(string question, long user = Owner, string perms = "read write") =>
            await Work.AskAsync(await As(user, perms), question, "UTC");

        public async Task DoneAsync(long id, DateTime? at = null, decimal? cost = null)
        {
            await Work.UpdateAsync(await As(Owner), id, new ItemInput(Status: "Done", CostUsd: cost));
            if (at is DateTime when)
            {
                foreach (var e in Db.WorkItemEvents.Where(e => e.ItemId == id && e.Type == "status" && e.NewValue == "Done")) e.AtUtc = when;
                await Db.SaveChangesAsync();
            }
        }
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);
    private static long Id(object o) => long.Parse(Json(o).GetProperty("id").GetString()!);
    private static List<string> Titles(WorkAnswer a) => a.Groups.SelectMany(g => g.Items).Select(i => Json(i).GetProperty("title").GetString()!).OrderBy(t => t).ToList();
    private static string Day(int fromToday) => DateTime.UtcNow.Date.AddDays(fromToday).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Overdue_lists_open_cards_due_before_today_only()
    {
        var w = await new World().StartAsync();
        await w.ItemAsync("factory-test late", Ana1, due: Day(-3));
        await w.ItemAsync("factory-test due today", Ana1, due: Day(0));
        await w.ItemAsync("factory-test later", Ana1, due: Day(4));
        var done = await w.ItemAsync("factory-test late but done", Ana1, due: Day(-5));
        await w.DoneAsync(done);
        var answer = (await w.Ask("what is overdue?"))!;
        Assert.Equal(new[] { "factory-test late" }, Titles(answer));
        Assert.Equal("1 item is overdue.", answer.Summary);
        Assert.Equal(1, answer.Total);
        Assert.Contains("due date before", answer.Filter);
    }

    [Fact]
    public async Task What_somebody_finished_last_week_uses_last_monday_to_sunday_and_states_it()
    {
        var w = await new World().StartAsync();
        var last = await w.ItemAsync("factory-test finished last week", Ana1, "InProgress");
        var current = await w.ItemAsync("factory-test finished now", Ana1, "InProgress");
        await w.DoneAsync(last, DateTime.UtcNow.AddDays(-7));
        await w.DoneAsync(current);
        var answer = (await w.Ask("what did Ana Analyst finish last week?"))!;
        Assert.Equal(new[] { "factory-test finished last week" }, Titles(answer));
        Assert.Contains("last week (", answer.Filter);
        Assert.Equal("Ana Analyst finished 1 item last week.", answer.Summary);
        Assert.Equal(new[] { "factory-test finished now" }, Titles((await w.Ask("what did Ana Analyst finish this week?"))!));
    }

    [Fact]
    public void Last_week_runs_from_monday_to_the_next_monday_where_the_asker_is()
    {
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc); // a Wednesday
        var (from, to, words) = WorkTrackerService.RangeOf(WorkWhen.LastWeek, "UTC", now);
        Assert.Equal(new DateTime(2026, 12, 7, 0, 0, 0), from);
        Assert.Equal(new DateTime(2026, 12, 14, 0, 0, 0), to);
        Assert.Contains("Mon 7 Dec 2026 to Sun 13 Dec 2026", words);
        var (yFrom, yTo, _) = WorkTrackerService.RangeOf(WorkWhen.Yesterday, "UTC", now);
        Assert.Equal((new DateTime(2026, 12, 15), new DateTime(2026, 12, 16)), (yFrom, yTo));
    }

    [Fact]
    public async Task Epics_at_risk_lists_only_epics_with_a_blocked_or_overdue_child_and_states_the_rule()
    {
        var w = await new World().StartAsync();
        var risky = await w.ItemAsync("factory-test risky epic", type: "Epic");
        var calm = await w.ItemAsync("factory-test calm epic", type: "Epic");
        var stuck = await w.ItemAsync("factory-test stuck child", Ana1, epic: risky);
        await w.Work.BlockAsync(await w.As(Owner), stuck, new BlockInput("waiting", null));
        await w.ItemAsync("factory-test late child", Ana1, epic: risky, due: Day(-2));
        await w.ItemAsync("factory-test fine child", Ana1, epic: calm, due: Day(10));
        var answer = (await w.Ask("which epics are at risk?"))!;
        Assert.Equal(1, answer.Total);
        Assert.Equal("1 epic is at risk. An epic is at risk when one of its open child cards is blocked or overdue.", answer.Summary);
        Assert.Equal(new[] { "factory-test late child", "factory-test stuck child" }, Titles(answer));
        Assert.Contains("factory-test risky epic", answer.Groups.Single().Title);
        Assert.Equal("1 blocked · 1 overdue", answer.Groups.Single().Note);
    }

    [Fact]
    public async Task Agents_yesterday_shows_per_agent_counts_summed_cost_and_cards_without_cost()
    {
        var w = await new World().StartAsync();
        var yesterday = DateTime.UtcNow.Date.AddDays(-1).AddHours(12);
        await w.DoneAsync(await w.ItemAsync("factory-test relay one", Relay, "InProgress"), yesterday, 1.25m);
        await w.DoneAsync(await w.ItemAsync("factory-test relay two", Relay, "InProgress"), yesterday, 0.75m);
        await w.DoneAsync(await w.ItemAsync("factory-test forge one", Forge, "InProgress"), yesterday);
        await w.DoneAsync(await w.ItemAsync("factory-test by a person", Ana1, "InProgress"), yesterday, 9m);
        await w.DoneAsync(await w.ItemAsync("factory-test today", Relay, "InProgress"), null, 5m);
        var answer = (await w.Ask("what did agents do yesterday and what did it cost?"))!;
        Assert.Equal(new[] { "factory-test forge one", "factory-test relay one", "factory-test relay two" }, Titles(answer));
        Assert.Equal("AI agents finished 3 items yesterday.", answer.Summary);
        Assert.Contains("$2.00 across 2 of 3 cards", answer.Notes!.Single());
        Assert.Contains("1 card has no cost recorded", answer.Notes!.Single());
        Assert.Equal("2 done · $2.00", answer.Groups.Single(g => g.Title.StartsWith("Relay")).Note);
        Assert.Equal("1 done · no cost recorded", answer.Groups.Single(g => g.Title.StartsWith("Forge")).Note);
    }

    [Fact]
    public async Task Follow_ups_keep_the_earlier_filter_and_add_the_new_one()
    {
        var w = await new World().StartAsync();
        foreach (var (who, title) in new[] { (Owner, "mine"), (Ana1, "ana's") })
            await w.Work.BlockAsync(await w.As(Owner), await w.ItemAsync($"factory-test {title}", who), new BlockInput("waiting", null));
        var first = WorkTrackerService.Canon(WorkTrackerService.Parse("what is blocked")!);
        var mine = WorkTrackerService.Compose(first, "only mine")!;
        Assert.Equal("what is blocked; only mine", mine);
        var answer = (await w.Ask(mine))!;
        Assert.Equal(new[] { "factory-test mine" }, Titles(answer));
        Assert.Contains("blocked and not Done, assigned to you", answer.Filter);
        var both = WorkTrackerService.Compose(mine, "by person")!;
        Assert.Equal("what is blocked; only mine; by person", both);
        Assert.Contains("grouped by person", (await w.Ask(both))!.Filter);
        var all = (await w.Ask("what is blocked; by person"))!;
        Assert.Equal(2, all.Total);
        Assert.Equal(2, all.Groups.Count);
        Assert.Null(WorkTrackerService.Compose(null, "only mine"));
        Assert.Null(await w.Ask("what is revenue doing; only mine")); // a data question stays a data question
    }

    [Theory]
    [InlineData("what is blocked in my team", WorkQuestion.Blocked)]
    [InlineData("What's blocked for my team?", WorkQuestion.Blocked)]
    [InlineData("what is overdue across the company", WorkQuestion.Overdue)]
    [InlineData("which epics are at risk in my team", WorkQuestion.EpicsAtRisk)]
    [InlineData("which items need me in my team", WorkQuestion.NeedsMe)]
    public void A_team_or_company_suffix_means_all_cards_the_asker_can_see(string text, WorkQuestion kind)
    {
        var q = WorkTrackerService.Parse(text);
        Assert.NotNull(q);
        Assert.Equal(kind, q!.Kind);
        Assert.False(q.OnlyMine);
        Assert.Null(WorkTrackerService.Parse("what is revenue doing in my team"));
    }

    [Fact]
    public async Task Blocked_in_my_team_names_the_projects_in_the_filter_line()
    {
        var w = await new World().StartAsync();
        await w.Work.BlockAsync(await w.As(Owner), await w.ItemAsync("factory-test stuck", Owner), new BlockInput("waiting", null));
        var answer = (await w.Ask("what is blocked in my team"))!;
        Assert.Equal(new[] { "factory-test stuck" }, Titles(answer));
        Assert.Contains("all projects you can see", answer.Filter);
    }

    [Fact]
    public async Task Two_people_with_one_first_name_are_asked_which_and_show_no_cards()
    {
        var w = await new World().StartAsync();
        await w.ItemAsync("factory-test ana work", Ana1, "InProgress");
        var answer = (await w.Ask("what did Ana finish last week?"))!;
        Assert.Contains("Which one do you mean?", answer.Summary);
        Assert.Empty(answer.Groups);
        Assert.Equal(0, answer.Total);
        Assert.Equal(new[] { "Ana Analyst", "Ana Archer" }, answer.Choices!.Select(c => c.Label).OrderBy(x => x));
        var picked = (await w.Ask(answer.Choices!.First(c => c.Label == "Ana Analyst").Question))!;
        Assert.Null(picked.Choices);
        Assert.StartsWith("Ana Analyst has finished nothing last week", picked.Summary);
        Assert.Contains("No person or AI agent named “Zed” was found.", (await w.Ask("what did Zed finish last week?"))!.Summary);
    }

    [Fact]
    public async Task More_than_twenty_cards_give_the_exact_total_and_a_more_count_and_never_call_a_model()
    {
        var w = await new World().StartAsync();
        for (var i = 0; i < 25; i++) await w.ItemAsync($"factory-test late {i}", Ana1, due: Day(-1));
        var answer = (await w.Ask("what is overdue?"))!; // the service has no model to call: counts come from queries
        Assert.Equal(25, answer.Total);
        Assert.Equal(20, answer.Groups.Sum(g => g.Items.Count));
        Assert.Equal(5, answer.More);
        Assert.Equal("25 items are overdue.", answer.Summary);
        Assert.StartsWith("/workiq/work", answer.BoardLink);
    }

    [Fact]
    public async Task Without_work_access_the_new_questions_show_nothing_and_chat_cannot_change_cards()
    {
        var w = await new World().StartAsync();
        await w.ItemAsync("factory-test secret", Ana1, due: Day(-1));
        foreach (var q in new[] { "what is overdue", "which epics are at risk", "what did agents do yesterday and what did it cost" })
        {
            var none = (await w.Ask(q, Bea, ""))!;
            Assert.Equal("You have no access to work items.", none.Summary);
            Assert.Equal(0, none.Total);
            Assert.Empty(none.Groups);
        }
        Assert.Null(await w.Ask("create a card called factory-test new"));
        Assert.Null(await w.Ask("mark factory-test secret done"));
        Assert.Null(await w.Ask("what is revenue doing?"));
        Assert.Single(w.Db.WorkItems);
    }
}
