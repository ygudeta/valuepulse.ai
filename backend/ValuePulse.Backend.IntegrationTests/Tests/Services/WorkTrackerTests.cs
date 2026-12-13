using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

public class WorkTrackerTests
{
    private const long Company = 1, Other = 2, Owner = 10, Bea = 13, Atlas = 20, Nova = 21, Bot = 22, Stranger = 90;

    private sealed class RecordingAudit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public readonly List<(string Action, bool Allowed, long? User, string? Via, string? Detail)> Entries = new();
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            Entries.Add((action, allowed, userId, via, detail));
            return Task.CompletedTask;
        }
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
        public readonly RecordingAudit Audit;
        public readonly WorkTrackerService Work;

        public World()
        {
            void User(long id, long company, string name, string kind = "person") =>
                Db.Users.Add(new UserDB { Id = id, CompanyId = company, Name = name, Email = $"u{id}@example.test", Kind = kind, Status = "active" });
            User(Owner, Company, "Olive Owner");
            User(Bea, Company, "Bea Business");
            User(Atlas, Company, "Atlas (AI agent)", "service");
            User(Nova, Company, "Nova (AI agent)", "service");
            User(Bot, Company, "Build bot", "service");
            User(Stranger, Other, "Sam Stranger");
            Db.SaveChanges();
            Audit = new RecordingAudit(Db);
            Work = new WorkTrackerService(Db, Audit, Targets);
        }

        public Task<WorkActor> As(long user, string perms = "read write", long company = Company, bool bearer = false) =>
            Work.ActorAsync(new ClaimsPrincipal(new ClaimsIdentity(perms.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => new Claim("scope", "work:" + p)), "test")),
                company, user, bearer);

        public Task<WorkActor> Admin() => As(Owner, "read write admin");

        public async Task<long> ProjectAsync() => Id(await Work.CreateProjectAsync(await Admin(), new ProjectInput("AI factory", "aif", null, null)));

        public async Task<long> ItemAsync(long actor, long project, long? assignee = null) =>
            Id(await Work.CreateAsync(await As(actor), new ItemInput(project, "factory-test item", AssigneeId: assignee)));
    }

    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o);
    private static long Id(object o) => long.Parse(Json(o).GetProperty("id").GetString()!);

    private static async Task<int> StatusOf(Func<Task> call) => (await Assert.ThrowsAsync<WorkTrackerException>(call)).Status;

    [Fact]
    public async Task Removing_a_link_is_recorded_in_the_history_and_the_audit()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        var owner = await w.Admin();
        var id = await w.ItemAsync(Owner, project);
        await w.Work.AddLinkAsync(owner, id, new LinkInput("PullRequest", null, "https://example.test/pr/1", null));
        var link = w.Db.WorkItemLinks.Single().Id;

        await w.Work.RemoveLinkAsync(owner, id, link);

        var removed = Json((await w.Work.HistoryAsync(owner, id)).Last());
        Assert.Equal("link.removed", removed.GetProperty("type").GetString());
        Assert.Equal("person", removed.GetProperty("actor").GetProperty("kind").GetString());
        Assert.Equal("session", removed.GetProperty("credential").GetString());
        Assert.Contains(w.Audit.Entries, e => e.Action.StartsWith("work.link") && e.Allowed && e.User == Owner && e.Via == "person/session"
                                              && e.Detail?.Contains("example.test") != true);
    }

    [Fact]
    public async Task Person_creates_moves_links_and_comments_with_a_full_history()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        var owner = await w.Admin();
        var created = Json(await w.Work.CreateAsync(owner, new ItemInput(project, "Ship it", Priority: "High", AssigneeId: Atlas, Labels: new() { "launch" }, DueDate: "2026-12-20")));
        Assert.Equal("AIF-1", created.GetProperty("key").GetString());
        Assert.Equal("Backlog", created.GetProperty("status").GetString());
        Assert.Equal("agent", created.GetProperty("assignee").GetProperty("kind").GetString());
        var id = Id(created);

        await w.Work.UpdateAsync(owner, id, new ItemInput(Status: "In progress"));
        await w.Work.UpdateAsync(owner, id, new ItemInput(Status: "InReview"));
        await w.Work.AddLinkAsync(owner, id, new LinkInput("PullRequest", null, "https://example.test/pr/1", null));
        await w.Work.CommentAsync(owner, id, "Please check");

        var history = (await w.Work.HistoryAsync(owner, id)).Select(Json).ToList();
        Assert.Equal(new[] { "created", "assignee", "status", "status", "link.added", "comment" }, history.Select(h => h.GetProperty("type").GetString()));
        Assert.All(history, h => Assert.Equal("person", h.GetProperty("actor").GetProperty("kind").GetString()));
        Assert.All(history, h => Assert.Equal("session", h.GetProperty("credential").GetString()));
        Assert.Contains(w.Audit.Entries, e => e is { Action: "work.item.create", Allowed: true, Via: "person/session" });
        Assert.Contains(w.Audit.Entries, e => e.Action == "work.comment");
        Assert.DoesNotContain(w.Audit.Entries, e => e.Detail?.Contains("Please check") == true);
    }

    [Fact]
    public async Task Agent_actions_are_attributed_to_the_agent_and_its_credential()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        var id = await w.ItemAsync(Atlas, project);
        var history = (await w.Work.HistoryAsync(await w.Admin(), id)).Select(Json).ToList();
        Assert.Equal("Atlas (AI agent)", history[0].GetProperty("actor").GetProperty("name").GetString());
        Assert.Equal("agent", history[0].GetProperty("actor").GetProperty("kind").GetString());
        Assert.Equal("agent-credential", history[0].GetProperty("credential").GetString());

        var agentsOnly = (await w.Work.WorkspaceHistoryAsync(await w.Admin(), "agent")).Select(Json).ToList();
        Assert.NotEmpty(agentsOnly);
        Assert.All(agentsOnly, h => Assert.Equal("agent", h.GetProperty("actor").GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task Read_only_callers_are_refused_and_each_refusal_is_recorded()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        var id = await w.ItemAsync(Owner, project);
        foreach (var user in new[] { Bea, Atlas })
        {
            var reader = await w.As(user, "read");
            Assert.Equal(403, await StatusOf(() => w.Work.CreateAsync(reader, new ItemInput(project, "x"))));
            Assert.Equal(403, await StatusOf(() => w.Work.UpdateAsync(reader, id, new ItemInput(Status: "Done"))));
            Assert.Equal(403, await StatusOf(() => w.Work.CommentAsync(reader, id, "x")));
            Assert.Equal(3, w.Db.WorkItemEvents.Count(e => e.ActorId == user && e.Type == "denied"));
            Assert.Equal(3, w.Audit.Entries.Count(e => e.User == user && !e.Allowed));
        }
        var nobody = await w.As(Bea, "");
        Assert.Equal(403, await StatusOf(() => w.Work.ListAsync(nobody, new ItemFilter())));
    }

    [Fact]
    public async Task Agent_changes_only_its_own_items_and_never_administers()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        var owners = await w.ItemAsync(Owner, project);
        var assigned = await w.ItemAsync(Owner, project, Atlas);
        var atlas = await w.As(Atlas, "read write admin");

        Assert.False(atlas.CanAdmin);
        Assert.Equal(403, await StatusOf(() => w.Work.UpdateAsync(atlas, owners, new ItemInput(Status: "Done"))));
        Assert.Equal(403, await StatusOf(() => w.Work.DeleteAsync(atlas, assigned)));
        Assert.Equal(403, await StatusOf(() => w.Work.CreateProjectAsync(atlas, new ProjectInput("Mine", "MINE", null, null))));
        Assert.Equal(403, await StatusOf(() => w.Work.WorkspaceHistoryAsync(atlas, null)));
        await w.Work.UpdateAsync(atlas, assigned, new ItemInput(Status: "InReview"));
        await w.Work.CommentAsync(atlas, owners, "Agents may comment on any item they can read");
        Assert.Equal("Backlog", w.Db.WorkItems.Single(i => i.Id == owners).Status);
    }

    [Fact]
    public async Task Another_companys_items_projects_and_assignees_are_not_found()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        var id = await w.ItemAsync(Owner, project);
        var stranger = await w.As(Stranger, "read write admin", Other);

        Assert.Equal(404, await StatusOf(() => w.Work.GetAsync(stranger, id)));
        Assert.Equal(404, await StatusOf(() => w.Work.UpdateAsync(stranger, id, new ItemInput(Status: "Done"))));
        Assert.Equal(404, await StatusOf(() => w.Work.CommentAsync(stranger, id, "x")));
        Assert.Equal(404, await StatusOf(() => w.Work.HistoryAsync(stranger, id)));
        Assert.Equal(404, await StatusOf(() => w.Work.CreateAsync(stranger, new ItemInput(project, "x"))));
        Assert.Equal(0, Json(await w.Work.ListAsync(stranger, new ItemFilter())).GetProperty("total").GetInt32());
        Assert.Empty(await w.Work.WorkspaceHistoryAsync(stranger, null));
        var owner = await w.Admin();
        Assert.Equal(404, await StatusOf(() => w.Work.UpdateAsync(owner, id, new ItemInput(AssigneeId: Stranger))));
        Assert.Equal(404, await StatusOf(() => w.Work.UpdateAsync(owner, id, new ItemInput(AssigneeId: Bot))));
    }

    [Theory]
    [InlineData("PullRequest", "http://example.test/pr/1")]
    [InlineData("Commit", "javascript:alert(1)")]
    [InlineData("Evidence", "https://user:pw@example.test/v.webm")]
    public async Task Only_plain_https_links_are_accepted(string kind, string url)
    {
        var w = new World();
        var id = await w.ItemAsync(Owner, await w.ProjectAsync());
        var owner = await w.Admin();
        Assert.Equal(400, await StatusOf(() => w.Work.AddLinkAsync(owner, id, new LinkInput(kind, null, url, null))));
        Assert.Empty(w.Db.WorkItemLinks);
    }

    [Fact]
    public async Task Internal_links_need_visibility_and_their_names_stay_private()
    {
        var w = new World();
        var id = await w.ItemAsync(Owner, await w.ProjectAsync());
        var doc = Guid.NewGuid();
        var owner = await w.Admin();
        Assert.Equal(404, await StatusOf(() => w.Work.AddLinkAsync(owner, id, new LinkInput("WorkDocument", null, null, doc.ToString()))));

        w.Targets.Visible[(doc, Owner)] = "factory-test salaries";
        var mine = Json(await w.Work.AddLinkAsync(owner, id, new LinkInput("WorkDocument", null, null, doc.ToString())));
        Assert.Equal("factory-test salaries", mine.GetProperty("links")[0].GetProperty("title").GetString());

        var bea = await w.As(Bea, "read");
        var theirs = JsonSerializer.Serialize(await w.Work.GetAsync(bea, id)) + JsonSerializer.Serialize(await w.Work.HistoryAsync(bea, id));
        Assert.DoesNotContain("salaries", theirs);
        Assert.Contains("Not shared with you", theirs);
    }

    [Fact]
    public async Task An_update_that_changes_nothing_is_recorded_without_restamping_the_item()
    {
        var w = new World();
        var id = await w.ItemAsync(Owner, await w.ProjectAsync(), Atlas);
        var stored = w.Db.WorkItems.Single(i => i.Id == id);
        var (by, at) = (stored.UpdatedBy, stored.UpdatedAt);
        var events = w.Db.WorkItemEvents.Count();

        await w.Work.UpdateAsync(await w.As(Atlas), id, new ItemInput(Title: " factory-test item ", Status: "Backlog", AssigneeId: Atlas, Labels: new(), Rank: stored.Rank));

        var added = w.Db.WorkItemEvents.OrderBy(e => e.Id).Skip(events).Single();
        Assert.Equal(("field", "none", Atlas, "agent"), (added.Type, added.Field, added.ActorId, added.ActorKind));
        Assert.Contains(w.Audit.Entries, e => e is { Action: "work.item.update", Allowed: true, Detail: "no changes" } && e.User == Atlas);
        var after = w.Db.WorkItems.Single(i => i.Id == id);
        Assert.Equal((by, at), (after.UpdatedBy, after.UpdatedAt));
    }

    [Fact]
    public async Task A_project_change_records_each_field_with_its_old_and_new_value()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        var owner = await w.Admin();
        var events = w.Db.WorkItemEvents.Count();

        await w.Work.UpdateProjectAsync(owner, project, new ProjectInput("factory-test renamed", "AIF", "Private notes", true));

        var added = w.Db.WorkItemEvents.OrderBy(e => e.Id).Skip(events).ToList();
        Assert.All(added, e => Assert.Equal(("field", (long?)project, (long?)null), (e.Type, e.ProjectId, e.ItemId)));
        Assert.Equal(new (string?, string?, string?)[]
        {
            ("project name", "AI factory", "factory-test renamed"),
            ("description", "", "changed"),
            ("archived", "no", "yes"),
        }, added.Select(e => (e.Field, e.OldValue, e.NewValue)));
        Assert.Contains(w.Audit.Entries, e => e is { Action: "work.project.update", Detail: "project name,description,archived" });
    }

    [Fact]
    public async Task A_project_key_cannot_be_changed_and_a_refused_change_saves_nothing()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        var owner = await w.Admin();
        var events = w.Db.WorkItemEvents.Count();

        Assert.Equal(400, await StatusOf(() => w.Work.UpdateProjectAsync(owner, project, new ProjectInput("factory-test renamed", "NEW", null, null))));

        Assert.Equal(events, w.Db.WorkItemEvents.Count());
        Assert.Equal(("AI factory", "AIF"), w.Db.WorkProjects.AsNoTracking().Where(p => p.Id == project).Select(p => new ValueTuple<string, string>(p.Name, p.Key)).Single());
    }

    [Fact]
    public async Task A_project_update_that_changes_nothing_is_still_recorded()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        var events = w.Db.WorkItemEvents.Count();

        await w.Work.UpdateProjectAsync(await w.Admin(), project, new ProjectInput("AI factory", "aif", null, false));

        var added = w.Db.WorkItemEvents.OrderBy(e => e.Id).Skip(events).Single();
        Assert.Equal(("field", "none"), (added.Type, added.Field));
        Assert.Contains(w.Audit.Entries, e => e is { Action: "work.project.update", Detail: "no changes" });
    }

    [Fact]
    public async Task Delete_is_soft_and_history_stays()
    {
        var w = new World();
        var id = await w.ItemAsync(Owner, await w.ProjectAsync());
        var owner = await w.Admin();
        await w.Work.DeleteAsync(owner, id);
        Assert.Equal(0, Json(await w.Work.ListAsync(owner, new ItemFilter())).GetProperty("total").GetInt32());
        Assert.Equal(404, await StatusOf(() => w.Work.GetAsync(owner, id)));
        Assert.NotNull(w.Db.WorkItems.Single(i => i.Id == id).DeletedAt);
        Assert.Contains(w.Db.WorkItemEvents, e => e.ItemId == id && e.Type == "created");
    }

    [Fact]
    public async Task Mcp_tools_create_update_comment_and_list_with_the_same_rules()
    {
        var w = new World();
        await w.ProjectAsync();
        var atlas = await w.As(Atlas);
        Task<object> Call(string tool, object args) => WorkMcpTools.CallAsync(w.Work, atlas, tool, Json(args), default);

        await Call("create_work_item", new { project = "AIF", title = "factory-test from MCP", assignee = "me" });
        await Call("update_work_item", new { item = "AIF-1", status = "InReview", add_links = new[] { new { kind = "Commit", url = "https://example.test/c/abc" } } });
        await Call("comment_work_item", new { item = "AIF-1", text = "Ready for review" });

        Assert.Equal(1, Json(await Call("list_work_items", new { status = "InReview", assignee = "me" })).GetProperty("total").GetInt32());
        Assert.Equal(0, Json(await Call("list_work_items", new { status = "Done" })).GetProperty("total").GetInt32());
        Assert.All(w.Db.WorkItemEvents.Where(e => e.ItemId != null), e => Assert.Equal("agent", e.ActorKind));
        Assert.DoesNotContain("Ready for review", WorkMcpTools.AuditArguments(Json(new { item = "AIF-1", text = "Ready for review" })));
        Assert.Equal(4, WorkMcpTools.Definitions.Length);
    }

    [Theory]
    [InlineData("Atlas (AI agent)", "Agent · Engineering", true)]
    [InlineData("Atlas (AI agent)", "Analyst", false)]
    [InlineData("Build bot", "Analyst", true)]
    [InlineData("Build bot", "Agent · Engineering", false)]
    public void Agent_roles_and_ai_agents_go_together(string name, string role, bool allowed) =>
        Assert.Equal(allowed, AgentRoles.IntegrationProblem(name, role) == null);
}
