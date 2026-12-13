using System.Data.Common;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Bad input and failed saves are refused with a useful message, never a 500.</summary>
public class WorkTrackerRefusalTests
{
    private const long Company = 5100, Owner = 5101;

    private sealed class Me : ICurrentUserContext
    {
        public long UserId => Owner;
        public long CompanyId => Company;
        public long RoleId => 1;
    }

    private sealed class Audit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private sealed class NoTargets : IWorkLinkTargets
    {
        public Task<string?> VisibleNameAsync(string kind, Guid id, WorkActor actor, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    /// <summary>Makes the next saves fail the way the database would.</summary>
    private sealed class FailingSave : SaveChangesInterceptor
    {
        public Exception? Error;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) =>
            Error == null ? ValueTask.FromResult(result) : throw Error;
    }

    private sealed class DatabaseError(string state) : DbException("factory-test database detail")
    {
        public override string SqlState => state;
    }

    private sealed class World
    {
        public readonly FailingSave Save = new();
        public readonly AppDbContext Db;
        public readonly WorkTrackerService Work;
        public readonly ClaimsPrincipal User = new(new ClaimsIdentity(
            new[] { "work:read", "work:write", "work:admin" }.Select(s => new Claim("scope", s)), "test"));

        public World()
        {
            Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(Save).Options);
            Db.Users.Add(new UserDB { Id = Owner, CompanyId = Company, Name = "Olive Owner", Email = "owner@factory-test.local", Kind = "person", Status = "active" });
            Db.SaveChanges();
            Work = new WorkTrackerService(Db, new Audit(Db), new NoTargets());
        }

        public Task<WorkActor> Admin() => Work.ActorAsync(User, Company, Owner, false);

        public async Task<(long Project, long Item)> ItemAsync()
        {
            var admin = await Admin();
            var project = Id(await Work.CreateProjectAsync(admin, new ProjectInput("factory-test", "FT", null, null)));
            return (project, Id(await Work.CreateAsync(admin, new ItemInput(project, "factory-test item"))));
        }

        public WorkTrackerController Controller() => new(Work, new Me())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = User } },
        };
    }

    private static long Id(object o) => long.Parse(JsonSerializer.SerializeToElement(o).GetProperty("id").GetString()!);
    private static async Task<int> StatusOf(Func<Task> call) => (await Assert.ThrowsAsync<WorkTrackerException>(call)).Status;

    private static bool Whole(string s) =>
        System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(s)) == s; // half an emoji does not survive

    [Fact]
    public async Task Shortened_history_and_link_titles_never_cut_an_emoji_in_half()
    {
        var w = new World();
        var (_, item) = await w.ItemAsync();
        var admin = await w.Admin();

        await w.Work.CommentAsync(admin, item, new string('a', 119) + "😀 and more");
        await w.Work.AddLinkAsync(admin, item, new LinkInput("PullRequest", new string('b', 299 - 1) + "😀", "https://example.test/" + new string('c', 400), null));
        await w.Work.AddLinkAsync(admin, item, new LinkInput("Commit", null, "https://example.test/" + new string('d', 400), null));

        Assert.All(w.Db.WorkItemEvents.ToList(), e => Assert.True(e.NewValue == null || Whole(e.NewValue), e.Type));
        Assert.All(w.Db.WorkItemLinks.ToList(), l => Assert.True(Whole(l.Title) && l.Title.Length <= 300));
    }

    [Fact]
    public async Task Input_the_database_cannot_hold_is_a_400()
    {
        var w = new World();
        var (project, item) = await w.ItemAsync();
        var admin = await w.Admin();
        const string nul = "factory-test \0";
        Task Link(LinkInput? l) => w.Work.UpdateAsync(admin, item, new ItemInput(AddLinks: new() { l! }));

        // short as typed, far over the column once the address is encoded
        Assert.Equal(400, await StatusOf(() => Link(new LinkInput("PullRequest", null, "https://example.test/" + new string('é', 500), null))));
        Assert.Equal(400, await StatusOf(() => Link(null)));
        Assert.Equal(400, await StatusOf(() => Link(new LinkInput("PullRequest", nul, "https://example.test/1", null))));
        Assert.Equal(400, await StatusOf(() => w.Work.CommentAsync(admin, item, nul)));
        Assert.Equal(400, await StatusOf(() => w.Work.UpdateAsync(admin, item, new ItemInput(Title: nul))));
        Assert.Equal(400, await StatusOf(() => w.Work.UpdateAsync(admin, item, new ItemInput(Description: nul))));
        Assert.Equal(400, await StatusOf(() => w.Work.CreateAsync(admin, new ItemInput(project, "factory-test", Labels: new() { nul }))));
        Assert.Equal(400, await StatusOf(() => w.Work.ListAsync(admin, new ItemFilter(Label: nul))));
        Assert.Empty(w.Db.WorkItemLinks);
        Assert.Empty(w.Db.WorkItemComments);
    }

    [Fact]
    public async Task A_page_far_past_the_end_is_empty()
    {
        var w = new World();
        await w.ItemAsync();

        var page = JsonSerializer.SerializeToElement(await w.Work.ListAsync(await w.Admin(), new ItemFilter(Page: int.MaxValue)));

        Assert.Equal(0, page.GetProperty("items").GetArrayLength());
    }

    [Theory]
    [InlineData("""{"item":"FT-1","text":"\ud800"}""")]
    [InlineData("""{"item":"\ud800","text":"factory-test"}""")]
    public async Task An_mcp_call_with_half_a_character_is_a_400(string json)
    {
        var w = new World();
        await w.ItemAsync();
        var admin = await w.Admin();
        var args = JsonDocument.Parse(json).RootElement;

        WorkMcpTools.AuditArguments(args);
        Assert.Equal(400, await StatusOf(() => WorkMcpTools.CallAsync(w.Work, admin, "comment_work_item", args, default)));
    }

    public static TheoryData<Exception, int> FailedSaves => new()
    {
        { new DbUpdateException("save", new DatabaseError("23505")), 409 },   // two people used the same project key at once
        { new DbUpdateException("save", new DatabaseError("22001")), 400 },   // a value the column can't hold
        { new DbUpdateConcurrencyException("save"), 409 },                    // changed by someone else meanwhile
    };

    [Theory]
    [MemberData(nameof(FailedSaves))]
    public async Task A_save_the_database_refuses_is_explained_over_rest_and_mcp(Exception error, int status)
    {
        var w = new World();
        await w.ItemAsync();
        w.Save.Error = error;

        var rest = Assert.IsType<ObjectResult>(await w.Controller().Comment(w.Db.WorkItems.Single().Id, new("factory-test"), default));
        var args = JsonDocument.Parse("""{"item":"FT-1","text":"factory-test"}""").RootElement;
        var mcp = await Assert.ThrowsAsync<WorkTrackerException>(async () => await WorkMcpTools.CallAsync(w.Work, await w.Admin(), "comment_work_item", args, default));

        Assert.Equal(status, rest.StatusCode);
        Assert.Equal(status, mcp.Status);
        Assert.DoesNotContain("database detail", JsonSerializer.Serialize(rest.Value) + mcp.Message);
        Assert.False(w.Db.ChangeTracker.HasChanges()); // nothing half-written is saved by a later write, such as the audit's
    }

    [Fact]
    public async Task A_database_that_is_down_is_not_reported_as_the_callers_mistake()
    {
        var w = new World();
        var (_, item) = await w.ItemAsync();
        w.Save.Error = new DbUpdateException("save", new DatabaseError("08006"));

        await Assert.ThrowsAsync<DbUpdateException>(() => w.Controller().Comment(item, new("factory-test"), default));
    }

    [Fact]
    public void A_request_that_cannot_be_read_is_answered_with_a_message_like_other_refusals()
    {
        var filter = typeof(WorkTrackerController).GetCustomAttributes(true).OfType<ActionFilterAttribute>().Single();
        var action = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        action.ActionDescriptor.Parameters = new List<ParameterDescriptor>
        {
            new() { Name = "input", BindingInfo = new() { BindingSource = Microsoft.AspNetCore.Mvc.ModelBinding.BindingSource.Body } },
        };
        action.ModelState.AddModelError("input", "The input field is required.");
        action.ModelState.AddModelError("$.projectId", "The JSON value could not be converted to System.Int64.");
        var context = new ActionExecutingContext(action, new List<IFilterMetadata>(), new Dictionary<string, object?>(), new object());

        filter.OnActionExecuting(context);

        var refused = JsonSerializer.Serialize(Assert.IsType<BadRequestObjectResult>(context.Result).Value);
        Assert.Contains("projectId", refused);
        Assert.DoesNotContain("input", refused);
        Assert.Contains("message", refused);
        Assert.DoesNotContain("System.Int64", refused); // internals stay out of the answer
        Assert.True(filter.Order < -2000); // ahead of the built-in model state answer
    }
}
