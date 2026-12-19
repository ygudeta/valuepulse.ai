using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>"Add as work card" on an action item of a PulseIQ answer: nothing before the click, one item per action, never from a source the person can't open.</summary>
public class WorkAnswerItemTests
{
    private const long Company = 6400, Owner = 6401, Bea = 6402;

    private sealed class Audit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private sealed class NoTargets : IWorkLinkTargets
    {
        public Task<string?> VisibleNameAsync(string kind, Guid id, WorkActor actor, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private static ClaimsPrincipal Scopes(params string[] s) => new(new ClaimsIdentity(s.Select(x => new Claim("scope", x)), "test"));

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly WorkTrackerService _work;
    private readonly WorkSourceService _sources;
    private readonly Guid _recording = Guid.NewGuid();

    public WorkAnswerItemTests()
    {
        _db.Users.AddRange(
            new UserDB { Id = Owner, CompanyId = Company, Name = "Olive Owner", Email = "o@factory-test.local", Kind = "person", Status = "active" },
            new UserDB { Id = Bea, CompanyId = Company, Name = "Bea Business", Email = "b@factory-test.local", Kind = "person", Status = "active" });
        _db.CollabRecordings.Add(new CollabRecordingDb { Id = _recording, CompanyId = Company, UserId = Owner, Title = "factory-test planning meeting", StartedAt = DateTime.UtcNow, Visibility = "private" });
        _db.SaveChanges();
        _work = new WorkTrackerService(_db, new Audit(_db), new NoTargets());
        _sources = new WorkSourceService(_db, _work, new CollabRecordingService(_db, null!, null!, new ConfigurationBuilder().Build(), NullLogger<CollabRecordingService>.Instance),
            new CollabChatService(_db, null!, null!, null!, null!));
    }

    private Task<WorkActor> As(long user) => _work.ActorAsync(Scopes("work:read", "work:write", "work:admin"), Company, user, false);

    private async Task<long> ProjectAsync()
    {
        var view = await _work.CreateProjectAsync(await As(Owner), new ProjectInput("factory-test", "FT", null, null));
        return long.Parse(System.Text.Json.JsonSerializer.SerializeToElement(view).GetProperty("id").GetString()!);
    }

    [Fact]
    public async Task The_form_creates_nothing_and_the_second_confirm_shows_the_existing_item()
    {
        var project = await ProjectAsync();
        var a = await As(Owner);
        var form = System.Text.Json.JsonSerializer.SerializeToElement(await _sources.AnswerFormAsync(a, "recording", _recording.ToString(), "Send the budget", "Olive Owner", "2026-12-24", default));
        Assert.Equal("Send the budget", form.GetProperty("title").GetString());
        Assert.Equal(Owner.ToString(), form.GetProperty("assigneeId").GetString());
        Assert.Equal(0, await _db.WorkItems.CountAsync()); // nothing before the click

        var input = new AnswerItemInput("recording", _recording.ToString(), 252, "Send the budget", "Recording at 4:12", "Olive Owner", "2026-12-24", null, null, project, null, null);
        await _sources.CreateFromAnswerAsync(a, input, default);
        Assert.Equal(1, await _db.WorkItems.CountAsync());
        var again = await Assert.ThrowsAsync<WorkTrackerException>(() => _sources.CreateFromAnswerAsync(a, input, default));
        Assert.Equal(409, again.Status);
        Assert.Contains("Already created as", again.Message);
        Assert.Equal(1, await _db.WorkItems.CountAsync());
        var src = await _db.WorkItemSources.SingleAsync();
        Assert.Equal(252, src.Second);
    }

    [Fact]
    public async Task A_source_the_person_cannot_open_gives_no_form_and_no_item()
    {
        var project = await ProjectAsync();
        var bea = await As(Bea);
        var e1 = await Assert.ThrowsAsync<WorkTrackerException>(() => _sources.AnswerFormAsync(bea, "recording", _recording.ToString(), "Send the budget", null, null, default));
        Assert.Equal(404, e1.Status);
        var e2 = await Assert.ThrowsAsync<WorkTrackerException>(() => _sources.CreateFromAnswerAsync(bea,
            new AnswerItemInput("recording", _recording.ToString(), 1, "Send the budget", null, null, null, null, null, project, null, null), default));
        Assert.Equal(404, e2.Status);
        Assert.Equal(0, await _db.WorkItems.CountAsync());
    }
}
