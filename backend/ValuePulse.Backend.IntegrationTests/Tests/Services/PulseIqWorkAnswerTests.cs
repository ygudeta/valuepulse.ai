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

/// <summary>PulseIQ answer checks for questions about work, and the board's query, blocked state and epics.</summary>
public class PulseIqWorkAnswerTests
{
    private const long Company = 1, Other = 2, Owner = 10, Bea = 13, Relay = 20, Forge = 21, Stranger = 90;

    private sealed class SilentAudit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private sealed class Targets : IWorkLinkTargets
    {
        public readonly Dictionary<(Guid, long), string> Visible = new();
        public Task<string?> VisibleNameAsync(string kind, Guid id, WorkActor actor, CancellationToken ct) =>
            Task.FromResult(Visible.GetValueOrDefault((id, actor.UserId)));
    }

    private sealed class World
    {
        public readonly AppDbContext Db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public readonly Targets Targets = new();
        public readonly WorkTrackerService Work;
        public long Project;

        public World()
        {
            void User(long id, long company, string name, string kind = "person") =>
                Db.Users.Add(new UserDB { Id = id, CompanyId = company, Name = name, Email = $"u{id}@example.test", Kind = kind, Status = "active" });
            User(Owner, Company, "Olive Owner");
            User(Bea, Company, "Bea Business");
            User(Relay, Company, "Relay (AI agent)", "service");
            User(Forge, Company, "Forge (AI agent)", "service");
            User(Stranger, Other, "Sam Stranger");
            Db.SaveChanges();
            Work = new WorkTrackerService(Db, new SilentAudit(Db), Targets);
        }

        public Task<WorkActor> As(long user, string perms = "read write", long company = Company) =>
            Work.ActorAsync(new ClaimsPrincipal(new ClaimsIdentity(perms.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => new Claim("scope", "work:" + p)), "test")),
                company, user, false);

        public async Task<World> StartAsync()
        {
            Project = Id(await Work.CreateProjectAsync(await As(Owner, "read write admin"), new ProjectInput("Agent factory", "fac", null, null)));
            return this;
        }

        public async Task<long> ItemAsync(string title, long? assignee = null, string status = "Backlog", long actor = Owner, string type = "Task", long? epic = null) =>
            Id(await Work.CreateAsync(await As(actor), new ItemInput(Project, title, Type: type, Status: status, AssigneeId: assignee, EpicId: epic)));

        public async Task<WorkAnswer?> Ask(string question, long user = Owner, string perms = "read write", long company = Company) =>
            await Work.AskAsync(await As(user, perms, company), question, "Europe/London");
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);
    private static long Id(object o) => long.Parse(Json(o).GetProperty("id").GetString()!);
    private static List<string> Titles(WorkAnswer a) => a.Groups.SelectMany(g => g.Items).Select(i => Json(i).GetProperty("title").GetString()!).OrderBy(t => t).ToList();
    private static List<string> Listed(object page) => Json(page).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString()!).OrderBy(t => t).ToList();
    private static async Task<int> StatusOf(Func<Task> call) => (await Assert.ThrowsAsync<WorkTrackerException>(call)).Status;

    // ------------------------------------------------------------------ the five owner questions

    [Fact]
    public async Task Who_is_working_on_a_topic_shows_only_items_in_progress_or_in_review()
    {
        var w = await new World().StartAsync();
        await w.ItemAsync("factory-test org chart layout", Relay, "InProgress");
        await w.ItemAsync("factory-test org chart export", Forge, "Backlog");
        var answer = (await w.Ask("who is working on the org chart?"))!;
        Assert.Equal(new[] { "factory-test org chart layout" }, Titles(answer));
        Assert.Equal("Relay (AI agent)", answer.Groups.Single().Title);
        Assert.StartsWith("/workiq/work?", answer.BoardLink);
    }

    [Fact]
    public async Task Who_is_working_on_says_nobody_and_labels_other_matches()
    {
        var w = await new World().StartAsync();
        await w.ItemAsync("factory-test org chart export", Forge);
        var answer = (await w.Ask("who is working on the org chart?"))!;
        Assert.StartsWith("Nobody is working on", answer.Summary);
        Assert.Single(Titles(answer));
    }

    [Fact]
    public async Task What_an_agent_is_doing_matches_its_work_profile()
    {
        var w = await new World().StartAsync();
        await w.ItemAsync("factory-test doing", Relay, "InProgress");
        await w.ItemAsync("factory-test reviewing", Relay, "InReview");
        var waiting = await w.ItemAsync("factory-test waiting", Relay);
        await w.ItemAsync("factory-test later", Relay);
        await w.Work.BlockAsync(await w.As(Owner), waiting, new BlockInput("needs a decision", Owner));
        var answer = (await w.Ask("what is Relay doing?"))!;
        Assert.Equal(new[] { "factory-test doing", "factory-test reviewing", "factory-test waiting" }, Titles(answer));
        var profile = Json(await w.Work.ProfileAsync(await w.As(Owner), Relay, "UTC"));
        Assert.Equal(1, profile.GetProperty("inProgress").GetArrayLength());
        Assert.Equal(1, profile.GetProperty("blocked").GetArrayLength());
    }

    [Fact]
    public async Task What_an_agent_finished_comes_from_history_this_week()
    {
        var w = await new World().StartAsync();
        var done = await w.ItemAsync("factory-test shipped", Forge, "InProgress");
        await w.ItemAsync("factory-test created as done", Forge, "Done"); // never moved, so history has no finish
        await w.Work.UpdateAsync(await w.As(Owner), done, new ItemInput(Status: "Done"));
        var answer = (await w.Ask("what did Forge finish this week?"))!;
        Assert.Equal(new[] { "factory-test shipped" }, Titles(answer));
        Assert.Equal("Forge finished 1 item this week.", answer.Summary);
    }

    [Fact]
    public async Task Needs_me_is_the_same_for_the_answer_and_the_filter_for_two_people()
    {
        var w = await new World().StartAsync();
        await w.ItemAsync("factory-test mine", Owner);
        await w.ItemAsync("factory-test my review", Relay, "InReview");
        var unblock = await w.ItemAsync("factory-test unblock me", Relay);
        await w.Work.BlockAsync(await w.As(Owner), unblock, new BlockInput("waiting", Bea));
        await w.ItemAsync("factory-test finished", Owner, "Done");
        foreach (var (user, expected) in new[] { (Owner, new[] { "factory-test mine", "factory-test my review" }), (Bea, new[] { "factory-test unblock me" }) })
        {
            var answer = (await w.Ask("which items need me?", user))!;
            Assert.Equal(expected, Titles(answer));
            Assert.Equal(expected, Listed(await w.Work.ListAsync(await w.As(user), new ItemFilter(NeedsMe: true))));
        }
    }

    [Fact]
    public async Task What_is_blocked_lists_blocked_items_and_says_nothing_when_there_are_none()
    {
        var w = await new World().StartAsync();
        var empty = (await w.Ask("what is blocked?"))!;
        Assert.Equal("Nothing is blocked.", empty.Summary);
        Assert.Empty(empty.Groups);
        var item = await w.ItemAsync("factory-test stuck", Relay, "InProgress");
        await w.Work.BlockAsync(await w.As(Owner), item, new BlockInput("waiting for access", null));
        Assert.Equal(new[] { "factory-test stuck" }, Titles((await w.Ask("What's blocked right now?"))!));
    }

    [Fact]
    public async Task An_unknown_name_is_said_not_found_and_a_data_question_is_left_to_pulseiq()
    {
        var w = await new World().StartAsync();
        var answer = (await w.Ask("what is Zed doing?"))!;
        Assert.Contains("No person or AI agent named “Zed” was found.", answer.Summary);
        Assert.Empty(answer.Groups);
        Assert.Null(await w.Ask("what is revenue doing?"));
        Assert.Null(await w.Ask("revenue by region"));
    }

    [Fact]
    public async Task No_work_access_and_another_company_get_no_titles_or_counts()
    {
        var w = await new World().StartAsync();
        var item = await w.ItemAsync("factory-test secret", Relay, "InProgress");
        await w.Work.BlockAsync(await w.As(Owner), item, new BlockInput("factory-test reason", null));

        var none = (await w.Ask("what is blocked?", Bea, ""))!;
        Assert.Equal("You have no access to work items.", none.Summary);
        Assert.Equal(0, none.Total);
        Assert.Empty(none.Groups);
        Assert.Empty(await w.Work.SearchAsync(await w.As(Bea, ""), "secret"));
        Assert.Equal(403, await StatusOf(async () => await w.Work.ProfileAsync(await w.As(Bea, ""), Relay, null)));
        Assert.Equal(403, await StatusOf(async () => await w.Work.BlockAsync(await w.As(Bea, ""), item, new BlockInput("x", null))));

        Assert.Equal("Nothing is blocked.", (await w.Ask("what is blocked?", Stranger, "read", Other))!.Summary);
        Assert.Empty(await w.Work.SearchAsync(await w.As(Stranger, "read", Other), "secret"));
        Assert.Equal(404, await StatusOf(async () => await w.Work.ProfileAsync(await w.As(Stranger, "read", Other), Relay, null)));
        Assert.Equal(404, await StatusOf(async () => await w.Work.UnblockAsync(await w.As(Stranger, "read write", Other), item)));
    }

    // ------------------------------------------------------------------ the board

    [Fact]
    public async Task Search_finds_an_item_by_key_title_description_or_comment()
    {
        var w = await new World().StartAsync();
        var id = await w.ItemAsync("factory-test alpha");
        await w.ItemAsync("factory-test beta");
        await w.Work.UpdateAsync(await w.As(Owner), id, new ItemInput(Description: "mentions a heron"));
        await w.Work.CommentAsync(await w.As(Owner), id, "and an otter");
        foreach (var text in new[] { "FAC-1", "alpha", "Heron", "otter" })
            Assert.Equal(new[] { "factory-test alpha" }, Listed(await w.Work.ListAsync(await w.As(Owner), new ItemFilter(Q: text))));
        Assert.Empty(Listed(await w.Work.ListAsync(await w.As(Owner), new ItemFilter(Q: "nothing-like-this"))));
    }

    [Fact]
    public async Task Moving_to_done_clears_the_block_and_both_are_in_the_history()
    {
        var w = await new World().StartAsync();
        var id = await w.ItemAsync("factory-test blocked", Owner);
        await w.Work.BlockAsync(await w.As(Owner), id, new BlockInput("waiting", null));
        Assert.Equal(400, await StatusOf(async () => await w.Work.BlockAsync(await w.As(Owner), id, new BlockInput("  ", null))));
        await w.Work.UpdateAsync(await w.As(Owner), id, new ItemInput(Status: "Done"));
        Assert.Empty(w.Db.WorkItemBlocks);
        var types = w.Db.WorkItemEvents.Where(e => e.ItemId == id).Select(e => e.Type).ToList();
        Assert.Contains("blocked", types);
        Assert.Contains("unblocked", types);
    }

    [Fact]
    public async Task An_agent_can_block_and_set_an_epic_only_on_items_it_may_change()
    {
        var w = await new World().StartAsync();
        var epic = await w.ItemAsync("factory-test epic", Owner, type: "Epic");
        var own = await w.ItemAsync("factory-test own", Relay);
        var theirs = await w.ItemAsync("factory-test theirs", Forge);
        var agent = await w.As(Relay);
        await w.Work.BlockAsync(agent, own, new BlockInput("waiting", Owner));
        await w.Work.UpdateAsync(agent, own, new ItemInput(EpicId: epic));
        await w.Work.UnblockAsync(agent, own);
        var events = w.Db.WorkItemEvents.Where(e => e.ItemId == own && e.ActorId == Relay).ToList();
        Assert.Equal(3, events.Count);
        Assert.All(events, e => Assert.Equal("agent", e.ActorKind));
        Assert.Equal(403, await StatusOf(async () => await w.Work.BlockAsync(agent, theirs, new BlockInput("no", null))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.UpdateAsync(agent, theirs, new ItemInput(EpicId: epic))));
    }

    [Fact]
    public async Task An_epic_shows_progress_and_everyone_working_under_it()
    {
        var w = await new World().StartAsync();
        var epic = await w.ItemAsync("factory-test epic", type: "Epic");
        await w.ItemAsync("factory-test one", Relay, "Done", epic: epic);
        var two = await w.ItemAsync("factory-test two", Forge, epic: epic);
        var view = Json(await w.Work.GetAsync(await w.As(Owner), epic)).GetProperty("item");
        Assert.Equal(1, view.GetProperty("progress").GetProperty("done").GetInt32());
        Assert.Equal(2, view.GetProperty("progress").GetProperty("total").GetInt32());
        Assert.Equal(2, view.GetProperty("members").GetArrayLength());
        Assert.Equal(400, await StatusOf(async () => await w.Work.UpdateAsync(await w.As(Owner), two, new ItemInput(EpicId: two))));
        Assert.Equal(400, await StatusOf(async () => await w.Work.UpdateAsync(await w.As(Owner), epic, new ItemInput(Type: "Task"))));
    }

    [Fact]
    public async Task A_cover_shows_only_to_someone_who_may_open_the_picture()
    {
        var w = await new World().StartAsync();
        var picture = Guid.NewGuid();
        w.Targets.Visible[(picture, Owner)] = "factory-test cover.png";
        var id = await w.ItemAsync("factory-test covered");
        await w.Work.AddLinkAsync(await w.As(Owner), id, new LinkInput("Cover", null, null, picture.ToString()));
        string? CoverFor(object detail) => Json(detail).GetProperty("item").GetProperty("coverFileId").GetString();
        Assert.Equal(picture.ToString(), CoverFor(await w.Work.GetAsync(await w.As(Owner), id)));
        Assert.Null(CoverFor(await w.Work.GetAsync(await w.As(Bea), id)));
    }

    [Fact]
    public void The_week_starts_on_monday_where_the_asker_is()
    {
        var now = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc); // a Sunday
        Assert.Equal(new DateTime(2026, 12, 7, 0, 0, 0), WorkTrackerService.WeekStartUtc("UTC", now));
        Assert.Equal(new DateTime(2026, 12, 7, 8, 0, 0), WorkTrackerService.WeekStartUtc("America/Los_Angeles", now));
    }
}
