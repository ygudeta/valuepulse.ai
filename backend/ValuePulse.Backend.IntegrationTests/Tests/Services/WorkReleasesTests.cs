using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Reports from history, releases and release notes (A31).</summary>
public class WorkReleasesTests
{
    private const long Company = 1, Owner = 10, Bea = 13, Atlas = 20;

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
        public readonly WikiService Wiki;
        public long Project;

        private World()
        {
            void User(long id, string name, string kind = "person") =>
                Db.Users.Add(new UserDB { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@example.test", Kind = kind, Status = "active" });
            User(Owner, "Olive Owner");
            User(Bea, "Bea Business");
            User(Atlas, "Atlas (AI agent)", "service");
            Db.SaveChanges();
            Work = new WorkTrackerService(Db, new QuietAudit(Db), new NoTargets());
            Wiki = new WikiService(Db, new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<WikiService>.Instance);
        }

        public static async Task<World> NewAsync()
        {
            var w = new World();
            w.Project = Id(await w.Work.CreateProjectAsync(await w.As(Owner, "read write admin"), new ProjectInput("Factory test", "ft", null, null)));
            await w.Work.EnableSprintsAsync(await w.As(Owner), w.Project);
            return w;
        }

        public Task<WorkActor> As(long user, string perms = "read write") =>
            Work.ActorAsync(new ClaimsPrincipal(new ClaimsIdentity(perms.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => new Claim("scope", "work:" + p)), "test")),
                Company, user, false);

        public async Task<long> ItemAsync(string title, int? points = null, string type = "Task", string status = "Backlog") =>
            Id(await Work.CreateAsync(await As(Owner), new ItemInput(ProjectId: Project, Title: "factory-test " + title, Type: type, Status: status, Points: points)));

        public async Task<long> ReleaseAsync(string name, string? target = null) =>
            Id(await Work.CreateReleaseAsync(await As(Owner), Project, new ReleaseInput(name, null, target, null)));

        public async Task AddAsync(long release, params long[] items) => await Work.AddReleaseItemsAsync(await As(Owner), release, new ReleaseItemsInput(items.ToList()));

        public async Task DoneAsync(long item) => await Work.UpdateAsync(await As(Owner), item, new ItemInput(Status: "Done"));
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);
    private static long Id(object o) => long.Parse(Json(o).GetProperty("id").GetString()!);
    private static async Task<int> StatusOf(Func<Task> call) => (await Assert.ThrowsAsync<WorkTrackerException>(call)).Status;
    private static string Day(int add) => DateTime.UtcNow.Date.AddDays(add).ToString("yyyy-MM-dd");

    [Fact]
    public async Task Burndown_is_replayed_from_history_and_velocity_freezes_at_completion()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var five = await w.ItemAsync("five", 5);
        var three = await w.ItemAsync("three", 3);
        var none = await w.ItemAsync("none");
        var sprint = Id(await w.Work.CreateSprintAsync(owner, w.Project, new SprintInput("factory-test Sprint", null, Day(0), Day(4))));
        await w.Work.MoveItemsAsync(owner, w.Project, new MoveInput(new() { five, three, none }, sprint));
        await w.Work.StartSprintAsync(owner, sprint, new SprintInput(null, null, null, null));
        await w.DoneAsync(five);

        var report = Json(await w.Work.BurndownAsync(owner, sprint));
        Assert.Equal(8, report.GetProperty("startScope").GetInt32());
        Assert.Equal(1, report.GetProperty("notEstimated").GetInt32());
        var today = report.GetProperty("days")[0];
        Assert.Equal(3, today.GetProperty("remaining").GetInt32());
        Assert.Equal(5, today.GetProperty("completedPoints").GetInt32());
        Assert.False(report.GetProperty("days")[1].GetProperty("hasLine").GetBoolean());

        // a story point change today never rewrites the starting scope
        await w.Work.UpdateAsync(owner, three, new ItemInput(Points: 8));
        Assert.Equal(8, Json(await w.Work.BurndownAsync(owner, sprint)).GetProperty("startScope").GetInt32());

        await w.Work.CompleteSprintAsync(owner, sprint, new CompleteInput("backlog", null, null));
        var velocity = Json(await w.Work.VelocityAsync(owner, w.Project));
        var row = velocity.GetProperty("sprints")[0];
        Assert.Equal(8, row.GetProperty("committed").GetInt32());
        Assert.Equal(5, row.GetProperty("completed").GetInt32());
        Assert.Equal(JsonValueKind.Null, velocity.GetProperty("average").ValueKind);
        // after completion the sprint is final and later changes do not move it
        await w.Work.UpdateAsync(owner, three, new ItemInput(Status: "Done"));
        Assert.Equal(5, Json(await w.Work.VelocityAsync(owner, w.Project)).GetProperty("sprints")[0].GetProperty("completed").GetInt32());
    }

    [Fact]
    public async Task A_planned_sprint_has_no_burndown_yet()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var sprint = Id(await w.Work.CreateSprintAsync(owner, w.Project, new SprintInput("factory-test Later", null, Day(3), Day(9))));
        var report = Json(await w.Work.BurndownAsync(owner, sprint));
        Assert.Equal("Planned", report.GetProperty("state").GetString());
        Assert.False(report.TryGetProperty("days", out _));
    }

    [Fact]
    public async Task A_release_needs_a_unique_name_and_an_item_is_in_one_release()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        Assert.Equal(400, await StatusOf(async () => await w.Work.CreateReleaseAsync(owner, w.Project, new ReleaseInput("", null, null, null))));
        var one = await w.ReleaseAsync("factory-test Release 1", "2020-01-01");
        Assert.Equal(400, await StatusOf(async () => await w.ReleaseAsync("FACTORY-TEST release 1")));
        var two = await w.ReleaseAsync("factory-test Release 2");
        var item = await w.ItemAsync("a");
        await w.AddAsync(one, item);
        Assert.Equal(409, await StatusOf(async () => await w.AddAsync(two, item)));
        await w.Work.AddReleaseItemsAsync(owner, two, new ReleaseItemsInput(new() { item }, Move: true));
        Assert.Equal(0, Json(await w.Work.ReleaseAsync(owner, one)).GetProperty("progress").GetProperty("items").GetInt32());
        Assert.True(Json(await w.Work.ReleaseAsync(owner, one)).GetProperty("release").GetProperty("overdue").GetBoolean());
    }

    [Fact]
    public async Task Progress_counts_items_done_points_and_unestimated_and_blocked_items_say_why()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var release = await w.ReleaseAsync("factory-test Release 1");
        var a = await w.ItemAsync("a", 5);
        var b = await w.ItemAsync("b", 3);
        var c = await w.ItemAsync("c");
        await w.AddAsync(release, a, b, c);
        await w.DoneAsync(a);
        await w.Work.BlockAsync(owner, b, new BlockInput("waiting for legal", null));
        var detail = Json(await w.Work.ReleaseAsync(owner, release));
        var p = detail.GetProperty("progress");
        Assert.Equal((3, 8, 1, 33, 1, 1), (p.GetProperty("items").GetInt32(), p.GetProperty("points").GetInt32(), p.GetProperty("done").GetInt32(),
            p.GetProperty("donePercent").GetInt32(), p.GetProperty("blocked").GetInt32(), p.GetProperty("notEstimated").GetInt32()));
        var blocked = detail.GetProperty("blocked").EnumerateArray().Single();
        Assert.Equal("waiting for legal", blocked.GetProperty("reasons")[0].GetString());
        await w.Work.UnblockAsync(owner, b);
        Assert.Equal(0, Json(await w.Work.ReleaseAsync(owner, release)).GetProperty("blocked").GetArrayLength());
    }

    [Fact]
    public async Task Marking_released_asks_what_to_do_with_open_items_and_refuses_a_future_date()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var one = await w.ReleaseAsync("factory-test Release 1");
        var done = await w.ItemAsync("done");
        var open = await w.ItemAsync("open");
        await w.AddAsync(one, done, open);
        await w.DoneAsync(done);
        Assert.Equal(400, await StatusOf(async () => await w.Work.MarkReleasedAsync(owner, one, new ReleaseDoneInput(Day(2), "leave", null, null))));
        Assert.Equal(400, await StatusOf(async () => await w.Work.MarkReleasedAsync(owner, one, new ReleaseDoneInput(null, null, null, null))));

        var released = Json(await w.Work.MarkReleasedAsync(owner, one, new ReleaseDoneInput(null, "move", null, "factory-test Release 2")));
        Assert.Equal("Released", released.GetProperty("release").GetProperty("state").GetString());
        Assert.Equal(1, released.GetProperty("progress").GetProperty("items").GetInt32());
        var list = Json(await w.Work.ReleasesAsync(owner, w.Project)).GetProperty("releases");
        Assert.Contains(list.EnumerateArray(), r => r.GetProperty("release").GetProperty("name").GetString() == "factory-test Release 2" && r.GetProperty("progress").GetProperty("items").GetInt32() == 1);
        Assert.Equal(409, await StatusOf(async () => await w.AddAsync(one, open)));

        var reopened = Json(await w.Work.ReopenReleaseAsync(owner, one));
        Assert.Equal("Unreleased", reopened.GetProperty("release").GetProperty("state").GetString());
        var history = reopened.GetProperty("history").EnumerateArray().Select(h => h.GetProperty("what").GetString()).ToList();
        Assert.Contains(history, h => h!.StartsWith("Released on"));
        Assert.Contains("Reopened", history);
    }

    [Fact]
    public async Task A_release_with_items_cannot_be_deleted_and_an_empty_one_can()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var one = await w.ReleaseAsync("factory-test Release 1");
        var item = await w.ItemAsync("a");
        await w.AddAsync(one, item);
        Assert.Equal(409, await StatusOf(async () => await w.Work.DeleteReleaseAsync(owner, one)));
        await w.Work.RemoveReleaseItemsAsync(owner, one, new ReleaseItemsInput(new() { item }));
        await w.Work.DeleteReleaseAsync(owner, one);
        Assert.Equal(404, await StatusOf(async () => await w.Work.ReleaseAsync(owner, one)));
    }

    [Fact]
    public async Task Readers_read_and_agents_and_readers_cannot_change_a_release()
    {
        var w = await World.NewAsync();
        var one = await w.ReleaseAsync("factory-test Release 1");
        var reader = await w.As(Bea, "read");
        var agent = await w.As(Atlas);
        Assert.Equal("factory-test Release 1", Json(await w.Work.ReleaseAsync(reader, one)).GetProperty("release").GetProperty("name").GetString());
        Assert.False(Json(await w.Work.ReleaseAsync(reader, one)).GetProperty("canWrite").GetBoolean());
        foreach (var who in new[] { reader, agent })
        {
            Assert.Equal(403, await StatusOf(async () => await w.Work.CreateReleaseAsync(who, w.Project, new ReleaseInput("factory-test x", null, null, null))));
            Assert.Equal(403, await StatusOf(async () => await w.Work.UpdateReleaseAsync(who, one, new ReleaseInput("factory-test y", null, null, null))));
            Assert.Equal(403, await StatusOf(async () => await w.Work.AddReleaseItemsAsync(who, one, new ReleaseItemsInput(new() { 1 }))));
            Assert.Equal(403, await StatusOf(async () => await w.Work.MarkReleasedAsync(who, one, new ReleaseDoneInput(null, null, null, null))));
            Assert.Equal(403, await StatusOf(async () => await w.Work.ReopenReleaseAsync(who, one)));
            Assert.Equal(403, await StatusOf(async () => await w.Work.DraftReleaseNotesAsync(who, one, w.Wiki)));
        }
        // an agent may read the reports
        Assert.Equal("factory-test Release 1", Json(await w.Work.ReleaseAsync(agent, one)).GetProperty("release").GetProperty("name").GetString());
    }

    [Fact]
    public async Task An_agent_reads_reports_over_MCP_but_every_release_change_is_refused()
    {
        var w = await World.NewAsync();
        var agent = await w.As(Atlas);
        var release = await w.ReleaseAsync("factory-test Release 1");
        Task<object> Call(string tool, object args) => WorkMcpTools.CallAsync(w.Work, agent, tool, Json(args), default, w.Wiki);

        Assert.Equal(1, Json(await Call("work_releases", new { project = "ft" })).GetProperty("releases").GetArrayLength());
        Assert.Equal("factory-test Release 1", Json(await Call("work_releases", new { release = release.ToString() })).GetProperty("release").GetProperty("name").GetString());
        Assert.Equal(0, Json(await Call("work_velocity_report", new { project = "ft" })).GetProperty("completedSprints").GetInt32());
        foreach (var action in new[] { "create", "update", "add_items", "released", "reopen", "delete", "draft_notes" })
            Assert.Equal(403, await StatusOf(async () => await Call("work_release_change", new { action, project = "ft", release = release.ToString(), name = "factory-test x", items = new[] { "FT-1" } })));
        Assert.Equal(1, await w.Db.WorkReleases.CountAsync());
        Assert.Equal(4, WorkMcpTools.ReportDefinitions.Length);
    }

    [Fact]
    public async Task Release_notes_use_done_items_only_in_a_private_space_and_never_overwrite()
    {
        var w = await World.NewAsync();
        var owner = await w.As(Owner);
        var release = await w.ReleaseAsync("factory-test Release 1");
        Assert.Equal(400, await StatusOf(async () => await w.Work.DraftReleaseNotesAsync(owner, release, w.Wiki)));
        var feature = await w.ItemAsync("shiny feature", type: "Feature");
        var fix = await w.ItemAsync("fixed crash", type: "Bug");
        var open = await w.ItemAsync("unfinished work");
        await w.AddAsync(release, feature, fix, open);
        await w.DoneAsync(feature);
        await w.DoneAsync(fix);

        var first = Json(await w.Work.DraftReleaseNotesAsync(owner, release, w.Wiki));
        Assert.Equal(2, first.GetProperty("itemsUsed").GetInt32());
        Assert.Equal("factory-test Release 1 release notes", first.GetProperty("title").GetString());
        var page = await w.Db.WikiPages.FirstAsync(p => p.Id == long.Parse(first.GetProperty("pageId").GetString()!));
        Assert.Contains("shiny feature", page.ContentHtml);
        Assert.Contains("fixed crash", page.ContentHtml);
        Assert.DoesNotContain("unfinished work", page.ContentHtml);
        Assert.Contains("Draft written by Olive Owner using the Work release notes writer. Items used: 2. Not included: 0 item(s) you cannot see.", page.ContentHtml);
        Assert.Contains("<h2>Features</h2>", page.ContentHtml);
        Assert.Contains("<h2>Fixes</h2>", page.ContentHtml);
        // the page lives in a space only its author can read
        var space = await w.Db.WikiSpaces.FirstAsync(s => s.Id == page.SpaceId);
        Assert.Equal("restricted", space.Visibility);
        Assert.Equal(Owner, space.OwnerUserId);
        // marking Released does not make notes, and a second draft is a new page
        var second = Json(await w.Work.DraftReleaseNotesAsync(owner, release, w.Wiki));
        Assert.Equal("factory-test Release 1 release notes (2)", second.GetProperty("title").GetString());
        Assert.Equal(2, await w.Db.WorkReleaseNotes.CountAsync());
    }

    [Fact]
    public async Task Marking_released_makes_no_notes()
    {
        var w = await World.NewAsync();
        var release = await w.ReleaseAsync("factory-test Release 1");
        var item = await w.ItemAsync("a");
        await w.AddAsync(release, item);
        await w.DoneAsync(item);
        await w.Work.MarkReleasedAsync(await w.As(Owner), release, new ReleaseDoneInput(null, null, null, null));
        Assert.Equal(0, await w.Db.WorkReleaseNotes.CountAsync());
        Assert.Equal(0, await w.Db.WikiPages.CountAsync());
    }
}
