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

/// <summary>Sprints, the ranked backlog and story points (A22).</summary>
public class WorkSprintsTests
{
    private const long Company = 1, Owner = 10, Bea = 13, Ana = 15, Atlas = 20;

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
            void User(long id, string name, string kind = "person") =>
                Db.Users.Add(new UserDB { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@example.test", Kind = kind, Status = "active" });
            User(Owner, "Olive Owner");
            User(Bea, "Bea Business");
            User(Ana, "Ana Analyst");
            User(Atlas, "Atlas (AI agent)", "service");
            Db.SaveChanges();
            Work = new WorkTrackerService(Db, new QuietAudit(Db), new NoTargets());
        }

        public static async Task<World> NewAsync()
        {
            var w = new World();
            w.Project = Id(await w.Work.CreateProjectAsync(await w.As(Owner, "read write admin"), new ProjectInput("Factory test", "ft", null, null)));
            return w;
        }

        public Task<WorkActor> As(long user, string perms = "read write") =>
            Work.ActorAsync(new ClaimsPrincipal(new ClaimsIdentity(perms.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => new Claim("scope", "work:" + p)), "test")),
                Company, user, false);

        public async Task<long> ItemAsync(long actor = Owner, ItemInput? input = null) =>
            Id(await Work.CreateAsync(await As(actor), (input ?? new ItemInput()) with { ProjectId = Project, Title = input?.Title ?? "factory-test item" }));

        public async Task<long> SprintAsync(string name, long actor = Owner) =>
            Id(await Work.CreateSprintAsync(await As(actor), Project, new SprintInput(name, "goal", "2026-12-21", "2026-12-31")));

        public async Task<JsonElement> BoardAsync(long user = Owner) => Json(await Work.SprintsAsync(await As(user), Project));

        public async Task<JsonElement> ItemViewAsync(long item) => Json(await Work.GetAsync(await As(Owner), item)).GetProperty("item");

        public async Task<string?> UndoBatchOf(object result) => Json(result).GetProperty("undoBatch").GetString();
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);
    private static long Id(object o) => long.Parse(Json(o).GetProperty("id").GetString()!);
    private static async Task<int> StatusOf(Func<Task> call) => (await Assert.ThrowsAsync<WorkTrackerException>(call)).Status;
    private static List<string> Ids(JsonElement list) => list.EnumerateArray().Select(e => e.GetString()!).ToList();

    [Fact]
    public async Task Points_are_one_of_the_scale_and_zero_is_not_empty()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync();
        var owner = await w.As(Owner);
        foreach (var bad in new[] { 4m, -1m, 2.5m, 22m })
            Assert.Equal(400, await StatusOf(async () => await w.Work.UpdateAsync(owner, item, new ItemInput(Points: bad))));
        Assert.Equal(JsonValueKind.Null, (await w.ItemViewAsync(item)).GetProperty("points").ValueKind);

        await w.Work.UpdateAsync(owner, item, new ItemInput(Points: 0));
        Assert.Equal(0, (await w.ItemViewAsync(item)).GetProperty("points").GetInt32());
        await w.Work.UpdateAsync(owner, item, new ItemInput(Points: 13));
        Assert.Equal(13, (await w.ItemViewAsync(item)).GetProperty("points").GetInt32());
        await w.Work.UpdateAsync(owner, item, new ItemInput(ClearPoints: true));
        Assert.Equal(JsonValueKind.Null, (await w.ItemViewAsync(item)).GetProperty("points").ValueKind);
    }

    [Fact]
    public async Task Points_can_be_undone_with_the_same_undo_as_other_changes()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync();
        var owner = await w.As(Owner);
        await w.Work.UpdateAsync(owner, item, new ItemInput(Points: 3));
        var changed = Json(await w.Work.UpdateAsync(owner, item, new ItemInput(Points: 8)));
        await w.Work.UndoAsync(owner, new() { changed.GetProperty("undoBatch").GetString() });
        Assert.Equal(3, (await w.ItemViewAsync(item)).GetProperty("points").GetInt32());
    }

    [Fact]
    public async Task A_project_without_sprints_has_no_sprint_data()
    {
        var w = await World.NewAsync();
        await w.ItemAsync();
        Assert.False((await w.BoardAsync()).GetProperty("enabled").GetBoolean());
        var projects = Json(await w.Work.ProjectsAsync(await w.As(Owner))).GetProperty("projects")[0];
        Assert.False(projects.GetProperty("sprints").GetBoolean());
    }

    [Fact]
    public async Task Rank_changes_only_the_moved_item_and_new_items_go_to_the_bottom()
    {
        var w = await World.NewAsync();
        await w.Work.EnableSprintsAsync(await w.As(Owner), w.Project);
        var a = await w.ItemAsync(); var b = await w.ItemAsync(); var c = await w.ItemAsync();
        Assert.Equal(new[] { a, b, c }.Select(x => x.ToString()), Ids((await w.BoardAsync()).GetProperty("backlog")));
        await w.Work.RankAsync(await w.As(Owner), w.Project, new RankInput(c, 1));
        Assert.Equal(new[] { c, a, b }.Select(x => x.ToString()), Ids((await w.BoardAsync()).GetProperty("backlog")));
        await w.Work.RankAsync(await w.As(Owner), w.Project, new RankInput(c, 3));
        Assert.Equal(new[] { a, b, c }.Select(x => x.ToString()), Ids((await w.BoardAsync()).GetProperty("backlog")));
        var d = await w.ItemAsync();
        Assert.Equal(d.ToString(), Ids((await w.BoardAsync()).GetProperty("backlog")).Last());
    }

    [Fact]
    public async Task A_sprint_needs_a_good_name_dates_and_goal()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        Assert.Equal(400, await StatusOf(async () => await w.Work.CreateSprintAsync(owner, w.Project, new SprintInput("", null, "2026-12-21", "2026-12-31"))));
        Assert.Equal(400, await StatusOf(async () => await w.Work.CreateSprintAsync(owner, w.Project, new SprintInput("S", new string('g', 256), "2026-12-21", "2026-12-31"))));
        var ex = await Assert.ThrowsAsync<WorkTrackerException>(async () => await w.Work.CreateSprintAsync(owner, w.Project, new SprintInput("S", null, "2026-12-31", "2026-12-21")));
        Assert.Equal("End date must be on or after the start date.", ex.Message);
        await w.SprintAsync("factory-test Sprint 1");
        Assert.Equal(400, await StatusOf(async () => await w.SprintAsync("FACTORY-TEST sprint 1")));
        Assert.True((await w.BoardAsync()).GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task Full_cycle_start_complete_undo_and_complete_again()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var items = new List<long>();
        for (var i = 0; i < 4; i++) items.Add(await w.ItemAsync(input: new ItemInput(AssigneeId: i < 2 ? Ana : Atlas, Points: new[] { 3m, 5m, 8m, 13m }[i])));
        var s1 = await w.SprintAsync("factory-test Sprint 1");
        var s2 = await w.SprintAsync("factory-test Sprint 2");

        Assert.Equal(400, await StatusOf(async () => await w.Work.StartSprintAsync(owner, s1, new SprintInput(null, null, null, null)))); // no items yet
        var move = await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(items, s1));
        Assert.Equal(4, Json(move).GetProperty("moved").GetInt32());
        await w.Work.StartSprintAsync(owner, s1, new SprintInput(null, null, null, null));
        var clash = await Assert.ThrowsAsync<WorkTrackerException>(async () => await w.Work.StartSprintAsync(owner, s2, new SprintInput(null, null, null, null)));
        Assert.Equal(409, clash.Status);
        Assert.Equal("factory-test Sprint 1 is already active. Complete it first.", clash.Message);

        // two cards done, then totals per person and agent
        await w.Work.UpdateAsync(owner, items[0], new ItemInput(Status: "Done"));
        await w.Work.UpdateAsync(owner, items[1], new ItemInput(Status: "Done"));
        var sprint = (await w.BoardAsync()).GetProperty("sprints").EnumerateArray().First(s => s.GetProperty("id").GetString() == s1.ToString());
        var totals = sprint.GetProperty("totals");
        Assert.Equal(29, totals.GetProperty("points").GetInt32());
        Assert.Equal(8, totals.GetProperty("donePoints").GetInt32());
        var rows = totals.GetProperty("perAssignee").EnumerateArray().ToList();
        Assert.Equal(new[] { "Ana Analyst", "Atlas (AI agent)" }, rows.Select(r => r.GetProperty("assignee").GetProperty("name").GetString()));
        Assert.Equal("agent", rows[1].GetProperty("assignee").GetProperty("kind").GetString());
        Assert.Equal(21, rows[1].GetProperty("points").GetInt32());

        // complete: the unfinished two go to the next sprint
        var done = Json(await w.Work.CompleteSprintAsync(owner, s1, new CompleteInput("sprint", s2, null)));
        Assert.Equal(2, done.GetProperty("moved").GetInt32());
        var after = await w.BoardAsync();
        Assert.Equal(2, after.GetProperty("sprints").EnumerateArray().First(s => s.GetProperty("id").GetString() == s2.ToString()).GetProperty("itemIds").GetArrayLength());
        var completed = after.GetProperty("sprints").EnumerateArray().First(s => s.GetProperty("id").GetString() == s1.ToString());
        Assert.Equal("Completed", completed.GetProperty("state").GetString());
        Assert.Equal(29, completed.GetProperty("record").GetProperty("points").GetInt32());

        // one undo puts the sprint and both items back
        await w.Work.UndoAsync(owner, new() { done.GetProperty("undoBatch").GetString() });
        after = await w.BoardAsync();
        Assert.Equal("Active", after.GetProperty("sprints")[0].GetProperty("state").GetString());
        Assert.Equal(4, after.GetProperty("sprints")[0].GetProperty("itemIds").GetArrayLength());

        // complete again, to the backlog: the unfinished items come back at the top, in their old order
        await w.Work.CompleteSprintAsync(owner, s1, new CompleteInput("backlog", null, null));
        after = await w.BoardAsync();
        Assert.Equal(new[] { items[2], items[3] }.Select(x => x.ToString()), Ids(after.GetProperty("backlog")));
        // no sprint is active any more, so a planned one can be started once it has items
        await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(new() { items[2] }, s2));
        await w.Work.StartSprintAsync(owner, s2, new SprintInput(null, null, null, null));
    }

    [Fact]
    public async Task Undo_of_a_complete_is_refused_when_an_item_moved_since()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var a = await w.ItemAsync(); var b = await w.ItemAsync();
        var s1 = await w.SprintAsync("S1");
        await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(new() { a, b }, s1));
        await w.Work.StartSprintAsync(owner, s1, new SprintInput(null, null, null, null));
        var done = Json(await w.Work.CompleteSprintAsync(owner, s1, new CompleteInput("backlog", null, null)));
        var s2 = await w.SprintAsync("S2");
        await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(new() { b }, s2)); // someone moved one of them
        var ex = await Assert.ThrowsAsync<WorkTrackerException>(async () => await w.Work.UndoAsync(owner, new() { done.GetProperty("undoBatch").GetString() }));
        Assert.Equal(409, ex.Status);
        Assert.Contains("ft-2", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Completed", (await w.BoardAsync()).GetProperty("sprints").EnumerateArray().First(s => s.GetProperty("id").GetString() == s1.ToString()).GetProperty("state").GetString());
    }

    [Fact]
    public async Task A_bulk_move_is_all_or_none_and_names_the_item_that_blocked_it()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var a = await w.ItemAsync(); var b = await w.ItemAsync();
        var done = await w.SprintAsync("Old");
        await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(new() { a }, done));
        await w.Work.StartSprintAsync(owner, done, new SprintInput(null, null, null, null));
        await w.Work.CompleteSprintAsync(owner, done, new CompleteInput("backlog", null, null)); // a is not done: back in the backlog
        var s2 = await w.SprintAsync("Next");
        var c = await w.ItemAsync();
        await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(new() { c }, s2));
        var ex = await Assert.ThrowsAsync<WorkTrackerException>(async () => await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(new() { a, b }, done)));
        Assert.Contains("is completed", ex.Message);
        Assert.Contains("FT-1", ex.Message);
        Assert.Equal(2, Ids((await w.BoardAsync()).GetProperty("backlog")).Count);
    }

    [Fact]
    public async Task Only_planned_empty_sprints_are_deleted_and_the_delete_is_undoable()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var item = await w.ItemAsync();
        var full = await w.SprintAsync("Full");
        await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(new() { item }, full));
        Assert.Equal(409, await StatusOf(async () => await w.Work.DeleteSprintAsync(owner, full)));
        var empty = await w.SprintAsync("Empty");
        var deleted = Json(await w.Work.DeleteSprintAsync(owner, empty));
        Assert.Equal(1, (await w.BoardAsync()).GetProperty("sprints").GetArrayLength());
        await w.Work.UndoAsync(owner, new() { deleted.GetProperty("undoBatch").GetString() });
        Assert.Equal(2, (await w.BoardAsync()).GetProperty("sprints").GetArrayLength());
    }

    [Fact]
    public async Task Read_only_people_can_see_but_not_start_complete_or_change()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var item = await w.ItemAsync();
        var s = await w.SprintAsync("S1");
        await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(new() { item }, s));
        var bea = await w.As(Bea, "read");
        Assert.Equal(1, (await w.BoardAsync(Bea)).GetProperty("sprints").GetArrayLength());
        Assert.Equal(403, await StatusOf(async () => await w.Work.StartSprintAsync(bea, s, new SprintInput(null, null, null, null))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.EnableSprintsAsync(bea, w.Project)));
        Assert.Equal(403, await StatusOf(async () => await w.Work.CreateSprintAsync(bea, w.Project, new SprintInput("X", null, "2026-12-21", "2026-12-31"))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.MoveItemsAsync(bea, w.Project, new MoveInput(new() { item }, 0))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.RankAsync(bea, w.Project, new RankInput(item, 1))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.UpdateAsync(bea, item, new ItemInput(Points: 5))));
        await w.Work.StartSprintAsync(owner, s, new SprintInput(null, null, null, null));
        Assert.Equal(403, await StatusOf(async () => await w.Work.CompleteSprintAsync(bea, s, new CompleteInput("backlog", null, null))));
        Assert.Equal("Active", (await w.BoardAsync()).GetProperty("sprints")[0].GetProperty("state").GetString());
    }

    [Fact]
    public async Task An_agent_sets_points_and_moves_only_its_own_items_and_never_plans_a_sprint()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var mine = await w.ItemAsync(input: new ItemInput(AssigneeId: Atlas));
        var other = await w.ItemAsync(input: new ItemInput(AssigneeId: Ana));
        var s = await w.SprintAsync("S1");
        var atlas = await w.As(Atlas);
        await w.Work.UpdateAsync(atlas, mine, new ItemInput(Points: 5));
        await w.Work.UpdateAsync(atlas, mine, new ItemInput(SprintId: s));
        Assert.Equal(5, (await w.ItemViewAsync(mine)).GetProperty("points").GetInt32());
        Assert.Equal(403, await StatusOf(async () => await w.Work.UpdateAsync(atlas, other, new ItemInput(Points: 5))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.UpdateAsync(atlas, other, new ItemInput(SprintId: s))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.CreateSprintAsync(atlas, w.Project, new SprintInput("Agent sprint", null, "2026-12-21", "2026-12-31"))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.StartSprintAsync(atlas, s, new SprintInput(null, null, null, null))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.CompleteSprintAsync(atlas, s, new CompleteInput("backlog", null, null))));
    }

    [Fact]
    public async Task Search_filters_by_sprint_active_none_and_name()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var a = await w.ItemAsync(); var b = await w.ItemAsync();
        var s = await w.SprintAsync("Sprint One");
        await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(new() { a }, s));
        await w.Work.StartSprintAsync(owner, s, new SprintInput(null, null, null, null));
        async Task<List<string>> Find(string q) =>
            Json(await w.Work.ListAsync(owner, new ItemFilter(Project: w.Project, Q: q))).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!).ToList();
        Assert.Equal(new[] { a.ToString() }, await Find("sprint:active"));
        Assert.Equal(new[] { b.ToString() }, await Find("sprint:none"));
        Assert.Equal(new[] { a.ToString() }, await Find("sprint:\"sprint one\""));
        Assert.Equal(new[] { a.ToString() }, Json(await w.Work.ListAsync(owner, new ItemFilter(Project: w.Project, Sprint: "active"))).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!));
        Assert.Equal("Sprint One", (await w.ItemViewAsync(a)).GetProperty("sprint").GetProperty("name").GetString());
    }
}
