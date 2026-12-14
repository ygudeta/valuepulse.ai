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

public class AgentWorkTests
{
    private const long Company = 1, Other = 2, Owner = 10, Bea = 13, Atlas = 20, Stranger = 90;
    /// <summary>A Wednesday.</summary>
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Audit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private sealed class Targets : IWorkLinkTargets
    {
        public readonly HashSet<(Guid, long)> Visible = new();
        public Task<string?> VisibleNameAsync(string kind, Guid id, WorkActor actor, CancellationToken ct) =>
            Task.FromResult(Visible.Contains((id, actor.UserId)) ? "factory-test document" : null);
    }

    private sealed class NoRecordings : IAgentRecordings
    {
        public Task<List<AgentRecording>> VisibleAsync(WorkActor viewer, long agentId, DateTime? since, CancellationToken ct) => Task.FromResult(new List<AgentRecording>());
    }

    private sealed class World
    {
        public readonly AppDbContext Db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public readonly Targets Targets = new();
        public readonly WorkTrackerService Work;
        public readonly AgentWorkService Views;
        private int _number;

        public World()
        {
            Db.Roles.Add(new RoleDB { Id = 5, CompanyId = Company, Name = "Agent · Engineering", Note = "", Status = "active", Scopes = new() });
            void User(long id, long company, string name, string kind = "person", long role = 0) =>
                Db.Users.Add(new UserDB { Id = id, CompanyId = company, Name = name, Email = $"u{id}@example.test", Kind = kind, Status = "active", RoleId = role });
            User(Owner, Company, "Olive Owner");
            User(Bea, Company, "Bea Business");
            User(Atlas, Company, "Atlas (AI agent)", "service", 5);
            User(Stranger, Other, "Sam Stranger");
            Db.WorkProjects.Add(new WorkProjectDb { Id = 1, CompanyId = Company, Key = "AIF", Name = "AI factory" });
            Db.WorkProjects.Add(new WorkProjectDb { Id = 2, CompanyId = Other, Key = "OTH", Name = "Other" });
            Db.SaveChanges();
            Work = new WorkTrackerService(Db, new Audit(Db), Targets);
            Views = new AgentWorkService(Db, Work, Targets, new NoRecordings());
        }

        /// <summary>An item with its status moves as (when, from, to).</summary>
        public WorkItemDb Item(string status, (DateTime At, string From, string To)[] moves, long? assignee = Atlas, long company = Company,
            bool deleted = false, decimal? cost = null)
        {
            var item = new WorkItemDb
            {
                CompanyId = company, ProjectId = company == Company ? 1 : 2, Number = ++_number, Title = $"factory-test {_number}", Status = status,
                AssigneeId = assignee, CreatedBy = Owner, CreatedAt = Now.AddDays(-30), DeletedAt = deleted ? Now : null,
            };
            Db.WorkItems.Add(item);
            Db.SaveChanges();
            if (cost != null)
                Db.WorkItemEvents.Add(new WorkItemEventDb { CompanyId = company, ItemId = item.Id, ActorId = Owner, Type = "field", Field = "cost (USD)", NewValue = cost.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            foreach (var m in moves)
                Db.WorkItemEvents.Add(new WorkItemEventDb { CompanyId = company, ItemId = item.Id, ActorId = Owner, Type = "status", Field = "status", OldValue = m.From, NewValue = m.To, AtUtc = m.At });
            Db.SaveChanges();
            return item;
        }

        public Task<WorkActor> As(long user, string perms = "read write") =>
            Work.ActorAsync(new ClaimsPrincipal(new ClaimsIdentity(perms.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => new Claim("scope", "work:" + p)), "test")),
                Company, user, false);

        public async Task<JsonElement> Dashboard(string? team = null) =>
            JsonSerializer.SerializeToElement(await Views.DashboardAsync(await As(Owner), 8, team, null, null, now: Now));

        public async Task<JsonElement> Profile(long viewer = Owner) =>
            JsonSerializer.SerializeToElement(await Views.ProfileAsync(await As(viewer), Atlas, 0, now: Now));
    }

    private static DateTime Utc(int day, int hour = 0, int minute = 0) => new(2026, 12, day, hour, minute, 0, DateTimeKind.Utc);
    private static double? Number(JsonElement e, string name) => e.GetProperty(name).ValueKind == JsonValueKind.Null ? null : e.GetProperty(name).GetDouble();

    [Fact]
    public void A_week_starts_Monday_at_midnight_UTC()
    {
        Assert.Equal(Utc(7), AgentWorkMath.WeekStart(Utc(7)));
        Assert.Equal(Utc(7), AgentWorkMath.WeekStart(Utc(13, 23, 59)));
        Assert.Equal(new DateTime(2026, 11, 30), AgentWorkMath.WeekStart(Utc(6, 23, 59)));
    }

    [Fact]
    public async Task Completion_is_the_last_move_to_Done_and_each_item_counts_once()
    {
        var w = new World();
        w.Item("Done", new[] { (Utc(1), "InProgress", "Done"), (Utc(2), "Done", "InProgress"), (Utc(8), "InProgress", "Done") });
        w.Item("InProgress", new[] { (Utc(1), "Backlog", "Done"), (Utc(2), "Done", "InProgress") }); // reopened
        w.Item("Done", new[] { (Utc(8), "Backlog", "Done") }, deleted: true);
        w.Item("Done", new[] { (Utc(8), "Backlog", "Done") }, assignee: null, company: Other);

        var d = await w.Dashboard();

        Assert.Equal(1, d.GetProperty("totals").GetProperty("completed").GetInt32());
        var row = Assert.Single(d.GetProperty("items").EnumerateArray());
        Assert.Equal("2026-12-07", row.GetProperty("week").GetString());
        Assert.Equal("Agent · Engineering", row.GetProperty("team").GetString());
    }

    [Fact]
    public async Task Cycle_time_review_pass_wait_and_cost_follow_the_definitions()
    {
        var w = new World();
        // passes review first time: 10 h cycle, waited 4 h, cost recorded
        w.Item("Done", new[] { (Utc(8, 0), "Backlog", "InProgress"), (Utc(8, 6), "InProgress", "InReview"), (Utc(8, 10), "InReview", "Done") }, cost: 12.5m);
        // sent back once: waits of 2 h and 6 h
        w.Item("Done", new[] { (Utc(7, 0), "Backlog", "InProgress"), (Utc(7, 1), "InProgress", "InReview"), (Utc(7, 3), "InReview", "InProgress"),
            (Utc(7, 4), "InProgress", "InReview"), (Utc(7, 10), "InReview", "Done") });
        // never In progress: left out of cycle time
        w.Item("Done", new[] { (Utc(8, 1), "Backlog", "Done") });

        var t = (await w.Dashboard()).GetProperty("totals");

        Assert.Equal(3, t.GetProperty("completed").GetInt32());
        Assert.Equal(2, t.GetProperty("cycleCount").GetInt32());
        Assert.Equal(10, Number(t, "medianCycleHours"));
        Assert.Equal(0.5, Number(t, "firstPassRate"));
        Assert.Equal(2, t.GetProperty("reviewedCount").GetInt32());
        Assert.Equal(4, Number(t, "medianWaitHours"));
        Assert.Equal(12.5, Number(t, "costPerItem"));
        Assert.Equal(1, t.GetProperty("costCount").GetInt32());
    }

    [Fact]
    public async Task No_recorded_cost_is_not_zero_and_a_team_filter_removes_other_teams()
    {
        var w = new World();
        w.Item("Done", new[] { (Utc(8), "Backlog", "Done") });
        w.Item("Done", new[] { (Utc(8), "Backlog", "Done") }, assignee: Bea);

        var all = await w.Dashboard();
        var team = await w.Dashboard("Agent · Engineering");

        Assert.Null(Number(all.GetProperty("totals"), "costPerItem"));
        Assert.Equal(2, all.GetProperty("totals").GetProperty("completed").GetInt32());
        Assert.Equal(1, team.GetProperty("totals").GetProperty("completed").GetInt32());
        Assert.Equal("Agent · Engineering", Assert.Single(team.GetProperty("byTeam").EnumerateArray()).GetProperty("team").GetString());
        Assert.Equal(Atlas.ToString(), Assert.Single(all.GetProperty("byAgent").EnumerateArray()).GetProperty("id").GetString());
    }

    [Fact]
    public async Task Done_by_is_the_assignee_at_the_move_and_reviewed_by_only_after_In_review()
    {
        var w = new World();
        var project = 1L;
        var owner = await w.As(Owner, "read write admin");
        var id = long.Parse(JsonSerializer.SerializeToElement(await w.Work.CreateAsync(owner, new ItemInput(project, "factory-test", AssigneeId: Atlas)))
            .GetProperty("id").GetString()!);
        await w.Work.UpdateAsync(owner, id, new ItemInput(Status: "InReview"));
        await w.Work.UpdateAsync(owner, id, new ItemInput(Status: "Done"));
        await w.Work.UpdateAsync(owner, id, new ItemInput(AssigneeId: Bea));

        var row = Assert.Single(JsonSerializer.SerializeToElement(await w.Views.DashboardAsync(owner, 8, null, null, null)).GetProperty("items").EnumerateArray());

        Assert.Equal("Atlas (AI agent)", row.GetProperty("doneBy").GetProperty("name").GetString());
        Assert.Equal("Olive Owner", row.GetProperty("reviewedBy").GetProperty("name").GetString());
    }

    [Theory]
    [InlineData(Bea)]      // a person
    [InlineData(Stranger)] // another company's account
    [InlineData(999)]      // nobody
    public async Task The_agent_filter_takes_only_agent_accounts(long id)
    {
        var w = new World();
        w.Item("Done", new[] { (Utc(8), "Backlog", "Done") });
        w.Item("Done", new[] { (Utc(8), "Backlog", "Done") }, assignee: Bea);
        var owner = await w.As(Owner);
        async Task<int> Completed(long? agent) => JsonSerializer.SerializeToElement(await w.Views.DashboardAsync(owner, 8, null, null, agent, now: Now))
            .GetProperty("totals").GetProperty("completed").GetInt32();

        Assert.Equal(2, await Completed(id)); // ignored: never one person's numbers
        Assert.Equal(1, await Completed(Atlas));
    }

    [Theory]
    [InlineData(Atlas, "Atlas (AI agent)")]
    [InlineData(null, null)]
    public async Task An_item_created_as_Done_keeps_its_Done_by_when_reassigned(long? atCreation, string? doneBy)
    {
        var w = new World();
        var owner = await w.As(Owner, "read write admin");
        var id = long.Parse(JsonSerializer.SerializeToElement(await w.Work.CreateAsync(owner,
            new ItemInput(1, "factory-test", Status: "Done", AssigneeId: atCreation))).GetProperty("id").GetString()!);
        foreach (var e in w.Db.WorkItemEvents) e.AtUtc = e.AtUtc.AddMinutes(-5); // the reassignments come later
        w.Db.SaveChanges();
        await w.Work.UpdateAsync(owner, id, new ItemInput(AssigneeId: Bea));
        await w.Work.UpdateAsync(owner, id, new ItemInput(AssigneeId: Owner));

        var row = Assert.Single(JsonSerializer.SerializeToElement(await w.Views.DashboardAsync(owner, 8, null, null, null)).GetProperty("items").EnumerateArray());

        var by = row.GetProperty("doneBy");
        Assert.Equal(doneBy, by.ValueKind == JsonValueKind.Null ? null : by.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Only_an_empty_date_clears_a_merge_date()
    {
        var w = new World();
        var owner = await w.As(Owner, "read write admin");
        var item = w.Item("InProgress", Array.Empty<(DateTime, string, string)>());
        const string url = "https://example.test/pr/1";
        await w.Work.AddLinkAsync(owner, item.Id, new LinkInput("PullRequest", null, url, null));
        Task Merge(string? date) => w.Work.UpdateAsync(owner, item.Id, new ItemInput(Merged: new() { new(Url: url, Date: date) }));
        async Task<string?> Recorded() => Assert.Single((await w.Profile()).GetProperty("pullRequests").EnumerateArray()).GetProperty("mergedDate").GetString();
        await Merge("2026-12-01");

        foreach (var none in new[] { null, " " })
            Assert.Equal(400, (await Assert.ThrowsAsync<WorkTrackerException>(() => Merge(none))).Status);
        Assert.Equal("2026-12-01", await Recorded());

        await Merge("");
        Assert.Null(await Recorded());
    }

    [Fact]
    public async Task A_document_is_listed_only_for_a_viewer_who_may_open_it()
    {
        var w = new World();
        var file = Guid.NewGuid();
        w.Db.WorkIqFiles.Add(new WorkIqFileDb { Id = file, CompanyId = Company, OwnerUserId = Atlas, Name = "x", Kind = "document", CreatedDate = Utc(8) });
        w.Db.SaveChanges();
        w.Targets.Visible.Add((file, Owner));

        Assert.Single((await w.Profile(Owner)).GetProperty("documents").EnumerateArray());
        var bea = await w.Profile(Bea);
        Assert.Empty(bea.GetProperty("documents").EnumerateArray());
        Assert.Empty(bea.GetProperty("activity").EnumerateArray());
    }

    [Fact]
    public async Task Recent_activity_drops_everything_about_a_deleted_item()
    {
        var w = new World();
        var owner = await w.As(Owner, "read write admin");
        var kept = w.Item("InProgress", Array.Empty<(DateTime, string, string)>());
        var assigned = w.Item("InProgress", Array.Empty<(DateTime, string, string)>());
        var actedOn = w.Item("InProgress", Array.Empty<(DateTime, string, string)>(), assignee: Bea); // the agent only acted on it
        await w.Work.CommentAsync(owner, kept.Id, "factory-test kept comment");
        await w.Work.CommentAsync(owner, assigned.Id, "factory-test secret comment");
        await w.Work.AddLinkAsync(owner, assigned.Id, new LinkInput("PullRequest", "factory-test secret link", "https://example.test/pr/secret", null));
        for (var n = 0; n < 25; n++) // newer than the kept comment: they must not crowd it out either
            w.Db.WorkItemEvents.Add(new WorkItemEventDb { CompanyId = Company, ItemId = actedOn.Id, ActorId = Atlas, ActorKind = "agent", Type = "comment", NewValue = "factory-test secret note", AtUtc = DateTime.UtcNow });
        w.Db.SaveChanges();
        await w.Work.DeleteAsync(owner, assigned.Id);
        await w.Work.DeleteAsync(owner, actedOn.Id);

        var activity = (await w.Profile(Bea)).GetProperty("activity");

        Assert.DoesNotContain("secret", activity.GetRawText());
        Assert.DoesNotContain(assigned.Title, activity.GetRawText());
        var only = Assert.Single(activity.EnumerateArray());
        Assert.Equal("factory-test kept comment", only.GetProperty("newValue").GetString());
    }

    [Fact]
    public async Task A_person_has_no_agent_profile()
    {
        var w = new World();
        var actor = await w.As(Owner);
        var refused = await Assert.ThrowsAsync<WorkTrackerException>(() => w.Views.ProfileAsync(actor, Bea, 30));
        Assert.Equal((404, "Agent not found."), (refused.Status, refused.Message));
    }

    [Fact]
    public async Task Both_read_views_refuse_a_caller_without_work_read()
    {
        var w = new World();
        var actor = await w.As(Owner, "");
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkTrackerException>(() => w.Views.DashboardAsync(actor, 8, null, null, null))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkTrackerException>(() => w.Views.ProfileAsync(actor, Atlas, 30))).Status);
    }

    [Fact]
    public async Task Negative_cost_is_refused_and_cost_and_merge_date_changes_are_in_the_history()
    {
        var w = new World();
        var owner = await w.As(Owner, "read write admin");
        var item = w.Item("InProgress", Array.Empty<(DateTime, string, string)>());
        const string url = "https://example.test/pr/1";
        await w.Work.AddLinkAsync(owner, item.Id, new LinkInput("PullRequest", null, url, null));

        Assert.Equal(400, (await Assert.ThrowsAsync<WorkTrackerException>(() => w.Work.UpdateAsync(owner, item.Id, new ItemInput(CostUsd: -1)))).Status);
        await w.Work.UpdateAsync(owner, item.Id, new ItemInput(CostUsd: 3.5m));
        await w.Work.UpdateAsync(owner, item.Id, new ItemInput(Merged: new() { new(Url: url, Date: "2026-12-01") }));

        var history = JsonSerializer.SerializeToElement(await w.Work.HistoryAsync(owner, item.Id)).EnumerateArray().ToList();
        Assert.Contains(history, e => e.GetProperty("field").GetString() == "cost (USD)" && e.GetProperty("newValue").GetString() == "3.50");
        Assert.Contains(history, e => e.GetProperty("type").GetString() == "link.merged" && e.GetProperty("newValue").GetString() == "2026-12-01");
        var pr = Assert.Single((await w.Profile()).GetProperty("pullRequests").EnumerateArray());
        Assert.Equal(("2026-12-01", "Olive Owner"), (pr.GetProperty("mergedDate").GetString(), pr.GetProperty("recordedBy").GetString()));
    }
}
