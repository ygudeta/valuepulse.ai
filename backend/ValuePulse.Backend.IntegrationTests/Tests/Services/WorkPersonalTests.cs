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

/// <summary>My work, inbox, following, mentions, reactions, reminders, approvals and undo.</summary>
public class WorkPersonalTests
{
    private const long Company = 1, Other = 2, Owner = 10, Bea = 13, Ana = 15, Atlas = 20, Stranger = 90;

    private sealed class QuietAudit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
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

        private World()
        {
            void User(long id, long company, string name, string kind = "person") =>
                Db.Users.Add(new UserDB { Id = id, CompanyId = company, Name = name, Email = $"u{id}@example.test", Kind = kind, Status = "active" });
            User(Owner, Company, "Olive Owner");
            User(Bea, Company, "Bea Business");
            User(Ana, Company, "Ana Analyst");
            User(Atlas, Company, "Atlas (AI agent)", "service");
            User(Stranger, Other, "Sam Stranger");
            Db.SaveChanges();
            Work = new WorkTrackerService(Db, new QuietAudit(Db), new NoTargets());
        }

        public static async Task<World> NewAsync()
        {
            var w = new World();
            w.Project = Id(await w.Work.CreateProjectAsync(await w.As(Owner, "read write admin"), new ProjectInput("Factory test", "ft", null, null)));
            return w;
        }

        public Task<WorkActor> As(long user, string perms = "read write", long company = Company) =>
            Work.ActorAsync(new ClaimsPrincipal(new ClaimsIdentity(perms.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => new Claim("scope", "work:" + p)), "test")),
                company, user, false);

        public async Task<long> ItemAsync(long actor = Owner, long? assignee = null, string? due = null, string type = "Task") =>
            Id(await Work.CreateAsync(await As(actor), new ItemInput(Project, "factory-test item", AssigneeId: assignee, DueDate: due, Type: type)));

        public async Task<string?> UpdateAsync(long actor, long item, ItemInput input) =>
            Json(await Work.UpdateAsync(await As(actor), item, input)).GetProperty("undoBatch").GetString();
        public async Task CommentAsync(long actor, long item, string text) => await Work.CommentAsync(await As(actor), item, text);
        public async Task<List<JsonElement>> InboxAsync(long user, string? box = null) =>
            Json(await Work.InboxAsync(await As(user), box)).GetProperty("entries").EnumerateArray().ToList();
        public async Task<List<string?>> KindsAsync(long user) => (await InboxAsync(user)).Select(e => e.GetProperty("kind").GetString()).Order().ToList();
        public WorkItemDb Item(long id) => Db.WorkItems.AsNoTracking().Single(i => i.Id == id);
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);
    private static long Id(object o) => long.Parse(Json(o).GetProperty("id").GetString()!);
    private static async Task<int> StatusOf(Func<Task> call) => (await Assert.ThrowsAsync<WorkTrackerException>(call)).Status;
    private static string Day(int fromToday) => DateTime.UtcNow.Date.AddDays(fromToday).ToString("yyyy-MM-dd");

    [Fact]
    public async Task My_work_puts_each_open_item_in_one_group()
    {
        var w = await World.NewAsync();
        var overdue = await w.ItemAsync(assignee: Ana, due: Day(-2));
        var today = await w.ItemAsync(assignee: Ana, due: Day(0));
        var soon = await w.ItemAsync(assignee: Ana, due: Day(7));
        var fresh = await w.ItemAsync(assignee: Ana, due: Day(8));
        var old = await w.ItemAsync(assignee: Ana);
        var done = await w.ItemAsync(assignee: Ana, due: Day(0));
        await w.UpdateAsync(Owner, done, new ItemInput(Status: "Done"));
        await w.ItemAsync(assignee: Bea, due: Day(0));
        foreach (var e in w.Db.WorkItemEvents.Where(e => e.ItemId == old && e.Type == "assignee")) e.AtUtc = DateTime.UtcNow.AddDays(-4);
        w.Db.SaveChanges();

        var mine = Json(await w.Work.MyWorkAsync(await w.As(Ana), Day(0))).GetProperty("items").EnumerateArray()
            .ToDictionary(x => long.Parse(x.GetProperty("item").GetProperty("id").GetString()!), x => x.GetProperty("group").GetString());

        Assert.Equal(5, mine.Count);
        Assert.Equal(("today", "today", "upcoming", "recent", "later"), (mine[overdue], mine[today], mine[soon], mine[fresh], mine[old]));
    }

    [Fact]
    public async Task Another_persons_changes_reach_the_inbox_and_ones_own_do_not()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync();
        await w.UpdateAsync(Ana, item, new ItemInput(AssigneeId: Owner));
        await w.CommentAsync(Ana, item, "factory-test note");
        await w.UpdateAsync(Ana, item, new ItemInput(Status: "InProgress"));
        await w.UpdateAsync(Ana, item, new ItemInput(DueDate: Day(3)));

        Assert.Equal(new[] { "assigned", "comment", "due", "status" }, await w.KindsAsync(Owner));
        Assert.Empty(await w.InboxAsync(Ana));
        Assert.All(await w.InboxAsync(Owner), e => Assert.Equal("Ana Analyst", e.GetProperty("actor").GetProperty("name").GetString()));
        Assert.Equal(4, await w.Work.UnreadAsync(await w.As(Owner)));
    }

    [Fact]
    public async Task Entries_are_marked_and_archived_only_by_their_owner()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync(assignee: Ana);
        var entry = long.Parse((await w.InboxAsync(Ana)).Single().GetProperty("id").GetString()!);

        Assert.Equal(404, await StatusOf(async () => await w.Work.MarkAsync(await w.As(Bea), entry, true, null)));
        await w.Work.MarkAsync(await w.As(Ana), entry, true, null);
        Assert.Equal(0, await w.Work.UnreadAsync(await w.As(Ana)));
        await w.Work.MarkAsync(await w.As(Ana), entry, false, null);
        Assert.Equal(1, await w.Work.UnreadAsync(await w.As(Ana)));
        await w.Work.MarkAsync(await w.As(Ana), entry, null, true);
        Assert.Empty(await w.InboxAsync(Ana));
        Assert.Single(await w.InboxAsync(Ana, "archived"));
        Assert.Equal(403, await StatusOf(async () => await w.Work.InboxAsync(await w.As(Ana, ""), null)));

        await w.Work.DeleteAsync(await w.As(Owner, "read write admin"), item);
        Assert.Empty(await w.InboxAsync(Ana, "archived"));
    }

    [Fact]
    public async Task A_mention_reaches_the_person_and_unfollow_stops_comment_entries()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync();

        await w.CommentAsync(Owner, item, "@Ana Analyst and @Atlas please look, not ana@example.test");
        Assert.Equal(new[] { "mention" }, await w.KindsAsync(Ana));
        Assert.Equal(new[] { "mention" }, await w.KindsAsync(Atlas));
        Assert.Empty(await w.InboxAsync(Bea));

        await w.CommentAsync(Owner, item, "second");
        Assert.Equal(new[] { "comment", "mention" }, await w.KindsAsync(Ana));
        await w.Work.FollowAsync(await w.As(Ana), item, false);
        await w.CommentAsync(Owner, item, "third");
        Assert.Equal(2, (await w.InboxAsync(Ana)).Count);
        Assert.False(Json(await w.Work.GetAsync(await w.As(Ana), item)).GetProperty("following").GetBoolean());

        // being mentioned again starts following again
        await w.CommentAsync(Owner, item, "@Ana Analyst once more");
        Assert.True(Json(await w.Work.GetAsync(await w.As(Ana), item)).GetProperty("following").GetBoolean());
    }

    [Fact]
    public async Task A_reaction_is_counted_and_taken_back()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync();
        await w.CommentAsync(Owner, item, "factory-test note");
        var comment = w.Db.WorkItemComments.Single().Id;

        await w.Work.ReactAsync(await w.As(Ana), comment, "👍");
        var two = Json(await w.Work.ReactAsync(await w.As(Bea), comment, "👍")).GetProperty("reactions")[0];
        Assert.Equal(2, two.GetProperty("count").GetInt32());
        Assert.True(two.GetProperty("mine").GetBoolean());
        await w.Work.ReactAsync(await w.As(Ana), comment, "👍");
        await w.Work.ReactAsync(await w.As(Bea), comment, "👍");
        Assert.Empty(w.Db.WorkReactions);

        Assert.Equal(400, await StatusOf(async () => await w.Work.ReactAsync(await w.As(Ana), comment, "x")));
        Assert.Equal(403, await StatusOf(async () => await w.Work.ReactAsync(await w.As(Ana, "read"), comment, "👍")));
        Assert.Equal(404, await StatusOf(async () => await w.Work.ReactAsync(await w.As(Stranger, company: Other), comment, "👍")));
    }

    [Fact]
    public async Task The_due_sweep_reminds_followers_once()
    {
        var w = await World.NewAsync();
        var tomorrow = await w.ItemAsync(assignee: Owner, due: Day(1));
        var late = await w.ItemAsync(assignee: Owner, due: Day(-1));
        await w.ItemAsync(assignee: Owner, due: Day(0));
        var finished = await w.ItemAsync(assignee: Owner, due: Day(-1));
        await w.UpdateAsync(Owner, finished, new ItemInput(Status: "Done"));

        Assert.Equal(2, await WorkTrackerService.SweepDueAsync(w.Db, DateTime.UtcNow));
        Assert.Equal(0, await WorkTrackerService.SweepDueAsync(w.Db, DateTime.UtcNow));

        var entries = await w.InboxAsync(Owner);
        Assert.Equal(new[] { "due_tomorrow", "overdue" }, await w.KindsAsync(Owner));
        Assert.Equal(new[] { tomorrow, late }.Order(), entries.Select(e => long.Parse(e.GetProperty("item").GetProperty("id").GetString()!)).Order());
    }

    [Fact]
    public async Task Only_the_assigned_person_decides_an_approval_and_the_requester_hears()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync(Atlas, assignee: Ana, type: "Approval");

        Assert.Equal(403, await StatusOf(async () => await w.Work.DecideAsync(await w.As(Atlas), item, "approve")));
        Assert.Equal(403, await StatusOf(async () => await w.Work.DecideAsync(await w.As(Owner), item, "approve")));
        Assert.Equal(403, await StatusOf(() => w.UpdateAsync(Atlas, item, new ItemInput(Status: "Done"))));
        Assert.Equal(403, await StatusOf(() => w.UpdateAsync(Atlas, item, new ItemInput(Type: "Task"))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.CreateAsync(await w.As(Atlas), new ItemInput(w.Project, "factory-test", Type: "Approval", Status: "Done"))));

        var decided = Json(await w.Work.DecideAsync(await w.As(Ana), item, "changes"));
        Assert.Equal(("InProgress", "Changes requested"), (decided.GetProperty("status").GetString(), decided.GetProperty("decision").GetString()));
        await w.Work.DecideAsync(await w.As(Ana), item, "approve");
        Assert.Equal("Done", w.Item(item).Status);
        Assert.Equal(409, await StatusOf(async () => await w.Work.DecideAsync(await w.As(Ana), item, "reject")));
        Assert.Contains(await w.InboxAsync(Atlas), e => e.GetProperty("kind").GetString() == "decision" && e.GetProperty("text").GetString() == "approved it");
    }

    [Fact]
    public async Task Undo_reverses_a_batch_or_nothing()
    {
        var w = await World.NewAsync();
        var one = await w.ItemAsync(assignee: Ana, due: Day(1));
        var two = await w.ItemAsync();
        var first = new List<string>
        {
            (await w.UpdateAsync(Owner, one, new ItemInput(Status: "InProgress", AssigneeId: Bea, DueDate: "")))!,
            (await w.UpdateAsync(Owner, two, new ItemInput(Priority: "High")))!,
        };
        Assert.Null(await w.UpdateAsync(Owner, two, new ItemInput(Priority: "High"))); // nothing changed, nothing to undo

        await w.Work.UndoAsync(await w.As(Owner), first);

        Assert.Equal(("Backlog", (long?)Ana, Day(1), "Medium"), (w.Item(one).Status, w.Item(one).AssigneeId, w.Item(one).DueDate!.Value.ToString("yyyy-MM-dd"), w.Item(two).Priority));
        Assert.Contains(w.Db.WorkItemEvents, e => e.ItemId == one && e.Type == "status" && e.NewValue == "Backlog");
        Assert.Equal(404, await StatusOf(async () => await w.Work.UndoAsync(await w.As(Owner), first)));

        var second = new List<string>
        {
            (await w.UpdateAsync(Owner, one, new ItemInput(Status: "InReview")))!,
            (await w.UpdateAsync(Owner, two, new ItemInput(Status: "InReview")))!,
        };
        await w.UpdateAsync(Ana, one, new ItemInput(Status: "Done"));
        var refused = await Assert.ThrowsAsync<WorkTrackerException>(async () => await w.Work.UndoAsync(await w.As(Owner), second));
        Assert.Equal(409, refused.Status);
        Assert.Contains("Ana Analyst changed the status", refused.Message);
        Assert.Equal("InReview", w.Item(two).Status);
        // someone else's batch is not the caller's to undo
        Assert.Equal(404, await StatusOf(async () => await w.Work.UndoAsync(await w.As(Ana), second)));
    }

    [Fact]
    public async Task An_agents_change_is_undone_from_history_unless_it_moved_on_or_the_viewer_cannot_write()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync(assignee: Atlas);
        await w.UpdateAsync(Atlas, item, new ItemInput(Status: "InProgress"));

        async Task<List<string>> Offered(string perms) => Json(await w.Work.HistoryAsync(await w.As(Owner, perms), item)).EnumerateArray()
            .Select(e => e.GetProperty("undoChangeId").GetString()).OfType<string>().ToList();

        var offered = Assert.Single(await Offered("read write"));
        Assert.Empty(await Offered("read"));
        var change = long.Parse(offered);
        Assert.Equal(403, await StatusOf(async () => await w.Work.UndoChangeAsync(await w.As(Bea, "read"), change)));

        await w.Work.UndoChangeAsync(await w.As(Owner), change);
        Assert.Equal("Backlog", w.Item(item).Status);
        Assert.Equal(409, await StatusOf(async () => await w.Work.UndoChangeAsync(await w.As(Owner), change)));

        await w.UpdateAsync(Atlas, item, new ItemInput(Status: "InProgress"));
        var again = long.Parse(Assert.Single(await Offered("read write")));
        await w.UpdateAsync(Ana, item, new ItemInput(Status: "Done"));
        var refused = await Assert.ThrowsAsync<WorkTrackerException>(async () => await w.Work.UndoChangeAsync(await w.As(Owner), again));
        Assert.Equal(409, refused.Status);
        Assert.Contains("Ana Analyst", refused.Message);
        Assert.Equal("Done", w.Item(item).Status);
    }

    /// <summary>The history lines of an item that offer Undo, newest first, as (change id, event type, field).</summary>
    private static async Task<List<(long Change, string Type, string Field)>> OfferedAsync(World w, long item) =>
        Json(await w.Work.HistoryAsync(await w.As(Owner), item)).EnumerateArray().Where(e => e.GetProperty("undoChangeId").GetString() != null)
            .Select(e => (long.Parse(e.GetProperty("undoChangeId").GetString()!), e.GetProperty("type").GetString()!, e.GetProperty("field").GetString() ?? ""))
            .Reverse().ToList();

    [Fact]
    public async Task Every_kind_of_change_an_agent_makes_is_undone_from_history()
    {
        var w = await World.NewAsync();
        var admin = await w.As(Owner, "read write admin");
        var epic = await w.ItemAsync(type: "Epic");
        var item = await w.ItemAsync(assignee: Atlas);
        // longer than one change row holds, with a two-part character across the boundary
        var before = new string('a', 499) + "🎉" + new string('b', 700);
        await w.UpdateAsync(Owner, item, new ItemInput(Description: before, Labels: new() { "one, two", "three" }));
        await w.UpdateAsync(Atlas, item, new ItemInput(Title: "factory-test renamed", Description: new string('c', 900), Type: "Bug",
            Labels: new() { "other" }, EpicId: epic, CostUsd: 2.5m,
            AddLinks: new() { new LinkInput("PullRequest", "PR", "https://example.test/pr/1", null) }));

        var offered = await OfferedAsync(w, item);
        Assert.Equal(new[] { "PullRequest", "cost (USD)", "description", "epic", "labels", "title", "type" }, offered.Select(o => o.Field).Order(StringComparer.Ordinal));
        // the history line itself never holds the description
        Assert.DoesNotContain("aaaa", Json(await w.Work.HistoryAsync(admin, item)).GetRawText());

        foreach (var (change, _, _) in offered) await w.Work.UndoChangeAsync(await w.As(Owner), change);

        var now = w.Item(item);
        Assert.Equal(("factory-test item", before, "Task"), (now.Title, now.Description, now.Type));
        Assert.Equal(new[] { "one, two", "three" }, now.Labels);
        Assert.Empty(w.Db.WorkItemEpics);
        Assert.Empty(w.Db.WorkItemLinks);
        var view = Json(await w.Work.GetAsync(admin, item)).GetProperty("item");
        Assert.Equal(JsonValueKind.Null, view.GetProperty("costUsd").ValueKind);
    }

    [Fact]
    public async Task An_agents_block_unblock_and_link_removal_are_undone_from_history()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync(assignee: Atlas);
        await w.UpdateAsync(Owner, item, new ItemInput(AddLinks: new() { new LinkInput("Evidence", "proof", "https://example.test/e", null) }));
        await w.Work.BlockAsync(await w.As(Atlas), item, new BlockInput("factory-test waiting", Ana));
        async Task UndoNewest() => await w.Work.UndoChangeAsync(await w.As(Owner), (await OfferedAsync(w, item))[0].Change);

        await UndoNewest();
        Assert.Empty(w.Db.WorkItemBlocks);

        await w.Work.BlockAsync(await w.As(Atlas), item, new BlockInput("factory-test again", Ana));
        await w.Work.UnblockAsync(await w.As(Atlas), item);
        await UndoNewest();
        Assert.Equal(("factory-test again", (long?)Ana), (w.Db.WorkItemBlocks.Single().Reason, w.Db.WorkItemBlocks.Single().UnblockerId));

        await w.Work.RemoveLinkAsync(await w.As(Atlas), item, w.Db.WorkItemLinks.Single().Id);
        await UndoNewest();
        Assert.Equal("https://example.test/e", w.Db.WorkItemLinks.Single().Url);
    }

    [Fact]
    public async Task An_agent_cannot_change_or_reopen_an_approval_a_person_has_decided()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync(Atlas, assignee: Ana, type: "Approval");
        await w.UpdateAsync(Atlas, item, new ItemInput(Title: "factory-test before the decision"));
        await w.Work.DecideAsync(await w.As(Ana), item, "changes");
        await w.UpdateAsync(Atlas, item, new ItemInput(Description: "revised as asked"));
        await w.Work.DecideAsync(await w.As(Ana), item, "approve");

        foreach (var input in new[]
                 {
                     new ItemInput(Title: "factory-test swapped"), new ItemInput(Description: "swapped"), new ItemInput(Status: "InProgress"),
                     new ItemInput(AddLinks: new() { new LinkInput("Evidence", "x", "https://example.test/x", null) }),
                 })
            Assert.Equal(403, await StatusOf(() => w.UpdateAsync(Atlas, item, input)));
        var earlier = (await OfferedAsync(w, item))[^1].Change;
        Assert.Equal(403, await StatusOf(async () => await w.Work.UndoChangeAsync(await w.As(Atlas), earlier)));
        Assert.Equal(("Done", "factory-test before the decision", "revised as asked"), (w.Item(item).Status, w.Item(item).Title, w.Item(item).Description));

        // still closed to the agent when a person reopens it, and still open to comments
        await w.UpdateAsync(Owner, item, new ItemInput(Status: "InProgress"));
        Assert.Equal(403, await StatusOf(() => w.UpdateAsync(Atlas, item, new ItemInput(Title: "factory-test swapped"))));
        await w.CommentAsync(Atlas, item, "factory-test note");
        await w.UpdateAsync(Ana, item, new ItemInput(Title: "factory-test edited by a person"));
    }
}
