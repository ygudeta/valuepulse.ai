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

/// <summary>Phase 2: subtasks, dependencies, dates and shifting, kinds, repeat, attachments and more than one project.</summary>
public class WorkStructureTests
{
    private const long Company = 1, Owner = 10, Bea = 13, Ana = 15, Atlas = 20;
    private static readonly Guid File = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private sealed class QuietAudit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    /// <summary>Only the owner may open the file.</summary>
    private sealed class OwnerOnlyFile : IWorkLinkTargets
    {
        public Task<string?> VisibleNameAsync(string kind, Guid id, WorkActor actor, CancellationToken ct) =>
            Task.FromResult<string?>(id == File && actor.UserId == Owner ? "factory-test plan.docx" : null);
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
            Work = new WorkTrackerService(Db, new QuietAudit(Db), new OwnerOnlyFile());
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
            Id(await Work.CreateAsync(await As(actor), (input ?? new ItemInput()) with { ProjectId = input?.ProjectId ?? Project, Title = input?.Title ?? "factory-test item" }));

        public async Task UpdateAsync(long actor, long item, ItemInput input) => await Work.UpdateAsync(await As(actor), item, input);

        public async Task<JsonElement> GetAsync(long item, long user = Owner) => Json(await Work.GetAsync(await As(user), item));

        public async Task<List<string?>> KindsAsync(long user) =>
            Json(await Work.InboxAsync(await As(user), null)).GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("kind").GetString()).Order().ToList();

        public async Task<WorkItemScheduleDb?> ScheduleAsync(long item) => await Db.WorkItemSchedules.AsNoTracking().FirstOrDefaultAsync(s => s.ItemId == item);
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);
    private static long Id(object o) => long.Parse(Json(o).GetProperty("id").GetString()!);
    private static async Task<int> StatusOf(Func<Task> call) => (await Assert.ThrowsAsync<WorkTrackerException>(call)).Status;
    private static string Day(int fromToday) => DateTime.UtcNow.Date.AddDays(fromToday).ToString("yyyy-MM-dd");
    private static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind != JsonValueKind.Null ? p.GetString() : null;

    [Fact]
    public async Task Subtasks_count_done_over_total_and_refuse_a_circle_and_a_sixth_level()
    {
        var w = await World.NewAsync();
        var top = await w.ItemAsync();
        var levels = new List<long> { top };
        for (var i = 1; i < 5; i++) levels.Add(await w.ItemAsync(input: new ItemInput(ParentId: levels[^1], AssigneeId: Ana, DueDate: Day(i))));

        Assert.Equal(400, await StatusOf(async () => await w.ItemAsync(input: new ItemInput(ParentId: levels[^1])))); // a sixth level
        Assert.Equal(400, await StatusOf(async () => await w.UpdateAsync(Owner, top, new ItemInput(ParentId: levels[2])))); // a circle
        Assert.Equal(400, await StatusOf(async () => await w.UpdateAsync(Owner, top, new ItemInput(ParentId: top))));

        await w.UpdateAsync(Owner, levels[1], new ItemInput(Status: "Done"));
        var progress = (await w.GetAsync(top)).GetProperty("item").GetProperty("subtasks");
        Assert.Equal((1, 1), (progress.GetProperty("done").GetInt32(), progress.GetProperty("total").GetInt32()));
        Assert.Equal(levels[1].ToString(), Json((await w.GetAsync(top)).GetProperty("subtasks")[0]).GetProperty("id").GetString());
        Assert.NotEqual("Done", (await w.GetAsync(top)).GetProperty("item").GetProperty("status").GetString()); // finishing subtasks does not close it

        await w.Work.DeleteAsync(await w.As(Owner, "read write admin"), top);
        // a deleted parent leaves its subtasks as top items
        Assert.Equal(JsonValueKind.Null, (await w.GetAsync(levels[1])).GetProperty("item").GetProperty("parent").ValueKind);
    }

    [Fact]
    public async Task Dependencies_show_waiting_until_the_blocker_is_done_and_tell_the_owner()
    {
        var w = await World.NewAsync();
        var blocker = await w.ItemAsync(input: new ItemInput(DueDate: Day(2)));
        var dependent = await w.ItemAsync(input: new ItemInput(AssigneeId: Ana, DueDate: Day(9)));
        await w.Work.AddBlockerAsync(await w.As(Owner), dependent, blocker.ToString());

        var view = await w.GetAsync(dependent);
        Assert.Single(view.GetProperty("blockedBy").EnumerateArray());
        Assert.Single((await w.GetAsync(blocker)).GetProperty("blocking").EnumerateArray());
        Assert.Single(view.GetProperty("item").GetProperty("waiting").GetProperty("on").EnumerateArray());

        // a circle of any length is refused
        var third = await w.ItemAsync();
        await w.Work.AddBlockerAsync(await w.As(Owner), blocker, third.ToString());
        Assert.Equal(400, await StatusOf(async () => await w.Work.AddBlockerAsync(await w.As(Owner), third, dependent.ToString())));
        Assert.Equal(400, await StatusOf(async () => await w.Work.AddBlockerAsync(await w.As(Owner), third, third.ToString())));
        await w.UpdateAsync(Owner, third, new ItemInput(Status: "Done"));
        Assert.DoesNotContain("unblocked", await w.KindsAsync(Ana)); // the blocker still waits on nothing else, but the dependent has another open blocker

        await w.UpdateAsync(Owner, blocker, new ItemInput(Status: "Done"));
        Assert.Contains("unblocked", await w.KindsAsync(Ana));
        Assert.Equal(JsonValueKind.Null, (await w.GetAsync(dependent)).GetProperty("item").GetProperty("waiting").ValueKind);
        await w.UpdateAsync(Owner, blocker, new ItemInput(Status: "InProgress"));
        await w.UpdateAsync(Owner, blocker, new ItemInput(Status: "Done"));
        Assert.Single((await w.KindsAsync(Ana)).Where(k => k == "unblocked")); // one entry, not one per finish
    }

    [Fact]
    public async Task A_rejected_approval_keeps_what_waits_on_it_waiting_and_agents_cannot_decide()
    {
        var w = await World.NewAsync();
        var approval = await w.ItemAsync(Ana, new ItemInput(Type: "Approval", AssigneeId: Owner));
        var dependent = await w.ItemAsync(input: new ItemInput(AssigneeId: Ana));
        await w.Work.AddBlockerAsync(await w.As(Owner), dependent, approval.ToString());

        Assert.Equal(403, await StatusOf(async () => await w.Work.DecideAsync(await w.As(Atlas), approval, "approve")));
        await w.Work.DecideAsync(await w.As(Owner), approval, "reject");

        var waiting = (await w.GetAsync(dependent)).GetProperty("item").GetProperty("waiting");
        Assert.Single(waiting.GetProperty("rejected").EnumerateArray());
        Assert.DoesNotContain("unblocked", await w.KindsAsync(Ana));

        var agents = await w.ItemAsync(Atlas, new ItemInput(Type: "Approval"));
        Assert.Equal(403, await StatusOf(async () => await w.UpdateAsync(Atlas, agents, new ItemInput(Status: "Done"))));
    }

    [Fact]
    public async Task Dates_are_checked_and_milestones_have_only_a_due_date()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync(input: new ItemInput(StartDate: Day(1), DueDate: Day(4), EffortHours: 6.5m));
        var saved = (await w.GetAsync(item)).GetProperty("item");
        Assert.Equal((Day(1), 6.5m), (saved.GetProperty("startDate").GetString(), saved.GetProperty("effortHours").GetDecimal()));

        Assert.Equal("Start date must be on or before the due date.", (await Assert.ThrowsAsync<WorkTrackerException>(async () => await w.UpdateAsync(Owner, item, new ItemInput(StartDate: Day(5))))).Message);
        Assert.Equal(400, await StatusOf(async () => await w.UpdateAsync(Owner, item, new ItemInput(EffortHours: 1001))));
        Assert.Equal(400, await StatusOf(async () => await w.UpdateAsync(Owner, item, new ItemInput(Repeat: "Hourly"))));
        Assert.Equal(400, await StatusOf(async () => await w.ItemAsync(input: new ItemInput(Repeat: "Weekly")))); // a repeat needs a due date
        Assert.Equal(400, await StatusOf(async () => await w.ItemAsync(input: new ItemInput(Type: "Milestone", StartDate: Day(1), DueDate: Day(2)))));
        var milestone = await w.ItemAsync(input: new ItemInput(Type: "Milestone", DueDate: Day(2)));
        Assert.Equal("Milestone", (await w.GetAsync(milestone)).GetProperty("item").GetProperty("type").GetString());
        Assert.Equal(Day(1), Text((await w.GetAsync(item)).GetProperty("item"), "startDate")); // the refused changes saved nothing
    }

    [Fact]
    public async Task A_date_shift_moves_exactly_what_was_listed_all_or_none_and_one_undo_reverses_it()
    {
        var w = await World.NewAsync();
        var blocker = await w.ItemAsync(input: new ItemInput(DueDate: Day(5)));
        var dependent = await w.ItemAsync(input: new ItemInput(AssigneeId: Ana, StartDate: Day(6), DueDate: Day(10)));
        var later = await w.ItemAsync(input: new ItemInput(StartDate: Day(11), DueDate: Day(12)));
        var done = await w.ItemAsync(input: new ItemInput(StartDate: Day(6), DueDate: Day(7), Status: "Done"));
        await w.Work.AddBlockerAsync(await w.As(Owner), dependent, blocker.ToString());
        await w.Work.AddBlockerAsync(await w.As(Owner), later, dependent.ToString());
        await w.Work.AddBlockerAsync(await w.As(Owner), done, blocker.ToString());

        await w.UpdateAsync(Owner, blocker, new ItemInput(DueDate: Day(8)));
        Assert.Contains("dates", await w.KindsAsync(Ana)); // the warning reaches the dependent's owner
        Assert.Single((await w.GetAsync(dependent)).GetProperty("clashes").EnumerateArray());

        var preview = Json(await w.Work.ShiftPreviewAsync(await w.As(Owner), blocker)).GetProperty("items");
        Assert.Equal(2, preview.GetArrayLength()); // the whole chain; the done item stays
        Assert.Equal((Day(8), Day(12)), (preview[0].GetProperty("newStart").GetString(), preview[0].GetProperty("newDue").GetString()));
        var lines = preview.EnumerateArray().Select(l => new ShiftLine(l.GetProperty("id").GetString()!, Text(l, "oldStart"), Text(l, "oldDue"), Text(l, "newStart"), Text(l, "newDue"))).ToList();

        // cancelling is not calling; a stale list, a half list and a person who may not change one move nothing
        Assert.Equal(409, await StatusOf(async () => await w.Work.ShiftAsync(await w.As(Owner), blocker, new ShiftInput(lines.Take(1).ToList()))));
        Assert.Equal(403, await StatusOf(async () => await w.Work.ShiftAsync(await w.As(Atlas), blocker, new ShiftInput(lines))));
        Assert.Equal(Day(6), Day((await w.ScheduleAsync(dependent))!.StartDate));
        Assert.Equal(Day(6), Day((await w.ScheduleAsync(done))!.StartDate));

        var moved = Json(await w.Work.ShiftAsync(await w.As(Owner), blocker, new ShiftInput(lines)));
        Assert.Equal(2, moved.GetProperty("moved").GetInt32());
        Assert.Equal(Day(8), Day((await w.ScheduleAsync(dependent))!.StartDate));
        Assert.Equal(Day(12), w.Db.WorkItems.Single(i => i.Id == dependent).DueDate!.Value.ToString("yyyy-MM-dd"));
        Assert.Equal(Day(6), Day((await w.ScheduleAsync(done))!.StartDate));

        await w.Work.UndoAsync(await w.As(Owner), new() { moved.GetProperty("undoBatch").GetString()! });
        Assert.Equal(Day(6), Day((await w.ScheduleAsync(dependent))!.StartDate));
        Assert.Equal(Day(10), w.Db.WorkItems.Single(i => i.Id == dependent).DueDate!.Value.ToString("yyyy-MM-dd"));
        Assert.Equal(Day(11), Day((await w.ScheduleAsync(later))!.StartDate));
    }

    private static string Day(DateTime? d) => d?.ToString("yyyy-MM-dd") ?? "";

    [Fact]
    public async Task A_repeating_item_makes_one_next_item_with_its_subtasks_however_often_it_is_finished()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync(input: new ItemInput(AssigneeId: Ana, StartDate: Day(1), DueDate: Day(3), Repeat: "Weekly"));
        await w.ItemAsync(input: new ItemInput(ParentId: item, DueDate: Day(2)));

        await w.UpdateAsync(Owner, item, new ItemInput(Status: "Done"));
        var copies = w.Db.WorkItems.Where(i => i.Id != item && i.Title == "factory-test item" && i.DueDate == DateTime.UtcNow.Date.AddDays(10)).ToList();
        var next = Assert.Single(copies);
        Assert.Equal((Ana, "Backlog"), (next.AssigneeId, next.Status));
        Assert.Equal(Day(8), Day((await w.ScheduleAsync(next.Id))!.StartDate));
        Assert.Equal(4, w.Db.WorkItems.Count()); // the item, its subtask and their two copies
        Assert.Equal(next.Id, (await w.ScheduleAsync(item))!.RepeatedAsId);

        await w.UpdateAsync(Owner, item, new ItemInput(Status: "InProgress"));
        await w.UpdateAsync(Owner, item, new ItemInput(Status: "Done"));
        Assert.Equal(4, w.Db.WorkItems.Count());
    }

    [Fact]
    public async Task An_attached_file_shows_its_name_only_to_someone_who_may_open_it()
    {
        var w = await World.NewAsync();
        var item = await w.ItemAsync();
        await w.Work.AddLinkAsync(await w.As(Owner), item, new LinkInput("Attachment", null, null, File.ToString()));

        var mine = (await w.GetAsync(item, Owner)).GetProperty("links")[0];
        Assert.Equal("factory-test plan.docx", mine.GetProperty("title").GetString());
        var theirs = (await w.GetAsync(item, Bea)).GetProperty("links")[0];
        Assert.Equal("Restricted file", theirs.GetProperty("title").GetString());
        Assert.Null(Text(theirs, "targetId"));
        Assert.Null(Text(theirs, "url"));
        Assert.Equal(404, await StatusOf(async () => await w.Work.AddLinkAsync(await w.As(Bea), item, new LinkInput("Attachment", null, null, File.ToString()))));
    }

    [Fact]
    public async Task An_item_in_a_second_project_keeps_its_key_and_its_home()
    {
        var w = await World.NewAsync();
        var second = Id(await w.Work.CreateProjectAsync(await w.As(Owner, "read write admin"), new ProjectInput("Second", "sc", null, null)));
        var item = await w.ItemAsync();

        await w.Work.AddProjectAsync(await w.As(Owner), item, second);
        Assert.Equal(1, Json(await w.Work.ListAsync(await w.As(Owner), new ItemFilter(Project: second))).GetProperty("total").GetInt32());
        Assert.Equal(1, Json(await w.Work.ListAsync(await w.As(Owner), new ItemFilter(Project: w.Project))).GetProperty("total").GetInt32());
        var shown = Json(await w.Work.ListAsync(await w.As(Owner), new ItemFilter(Project: second))).GetProperty("items")[0];
        Assert.StartsWith("FT-", shown.GetProperty("key").GetString());

        await w.UpdateAsync(Owner, item, new ItemInput(Title: "factory-test renamed"));
        Assert.Equal("factory-test renamed", Json(await w.Work.ListAsync(await w.As(Owner), new ItemFilter(Project: second))).GetProperty("items")[0].GetProperty("title").GetString());

        Assert.Equal(400, await StatusOf(async () => await w.Work.RemoveProjectAsync(await w.As(Owner), item, w.Project)));
        await w.Work.RemoveProjectAsync(await w.As(Owner), item, second);
        Assert.Equal(0, Json(await w.Work.ListAsync(await w.As(Owner), new ItemFilter(Project: second))).GetProperty("total").GetInt32());
        Assert.Equal(1, Json(await w.Work.ListAsync(await w.As(Owner), new ItemFilter(Project: w.Project))).GetProperty("total").GetInt32());
    }
}
