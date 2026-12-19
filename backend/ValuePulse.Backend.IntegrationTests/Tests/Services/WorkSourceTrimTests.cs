using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkTracker;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Action items from trimmed (skipped) minutes of a recording never reach the work tracker (A29).</summary>
public class WorkSourceTrimTests
{
    private const long Company = 5300, Owner = 5301;

    private sealed class Audit(AppDbContext db) : AccessEventLog(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance)
    {
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private sealed class NoTargets : IWorkLinkTargets
    {
        public Task<string?> VisibleNameAsync(string kind, Guid id, WorkActor actor, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private static readonly string Notes = JsonSerializer.Serialize(new
    {
        actionItems = new object[]
        {
            new { task = "Send the budget", owner = (string?)null, due = (string?)null, at = 95.4 },   // inside the cut 60-120
            new { task = "Plan the offsite", owner = (string?)null, due = (string?)null, at = 310 },
        },
    });

    private static (AppDbContext Db, WorkSourceService Sources, WorkTrackerService Work, Guid Recording) World()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new UserDB { Id = Owner, CompanyId = Company, Name = "Olive Owner", Email = "o@factory-test.local", Kind = "person", Status = "active" });
        var rec = Guid.NewGuid();
        db.CollabRecordings.Add(new CollabRecordingDb { Id = rec, CompanyId = Company, UserId = Owner, Title = "factory-test trimmed meeting", StartedAt = DateTime.UtcNow, Visibility = "private", Status = "ready", NotesJson = Notes });
        db.SaveChanges();
        var work = new WorkTrackerService(db, new Audit(db), new NoTargets());
        var sources = new WorkSourceService(db, work, new CollabRecordingService(db, null!, null!, new ConfigurationBuilder().Build(), NullLogger<CollabRecordingService>.Instance),
            new CollabChatService(db, null!, null!, null!, null!));
        return (db, sources, work, rec);
    }

    private static Task<WorkActor> Admin(WorkTrackerService work) =>
        work.ActorAsync(new ClaimsPrincipal(new ClaimsIdentity(new[] { "work:read", "work:write", "work:admin" }.Select(x => new Claim("scope", x)), "test")), Company, Owner, false);

    private static List<string> Tasks(object o) => JsonSerializer.SerializeToElement(o, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        .GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("task").GetString()!).ToList();

    [Fact]
    public async Task Without_trims_every_action_item_is_listed()
    {
        var w = World();
        Assert.Equal(new[] { "Send the budget", "Plan the offsite" }, await Listed(w));
    }

    [Fact]
    public async Task A_trimmed_recording_lists_nothing_until_its_trimmed_notes_are_written()
    {
        var w = World();
        w.Db.CollabRecordingTrims.Add(new CollabRecordingTrimDb { RecordingId = w.Recording, StartSeconds = 60, EndSeconds = 120, CreatedBy = Owner });
        w.Db.SaveChanges();
        Assert.Empty(await Listed(w));
    }

    [Fact]
    public async Task A_trimmed_recording_lists_only_items_from_its_trimmed_notes()
    {
        var w = World();
        w.Db.CollabRecordingTrims.Add(new CollabRecordingTrimDb { RecordingId = w.Recording, StartSeconds = 60, EndSeconds = 120, CreatedBy = Owner });
        var key = CollabTrims.Key(new List<CollabRange> { new(60, 120) });
        w.Db.CollabRecordingTrimSummaries.Add(new CollabRecordingTrimSummaryDb
        {
            RecordingId = w.Recording, TrimKey = key, Summary = "trimmed",
            NotesJson = JsonSerializer.Serialize(new { actionItems = new object[] { new { task = "Plan the offsite", owner = (string?)null, due = (string?)null, at = 250 } } }),
        });
        w.Db.SaveChanges();
        Assert.Equal(new[] { "Plan the offsite" }, await Listed(w));
    }

    [Fact]
    public async Task Notes_written_for_an_older_trim_are_not_used()
    {
        var w = World();
        w.Db.CollabRecordingTrims.Add(new CollabRecordingTrimDb { RecordingId = w.Recording, StartSeconds = 60, EndSeconds = 120, CreatedBy = Owner });
        w.Db.CollabRecordingTrimSummaries.Add(new CollabRecordingTrimSummaryDb { RecordingId = w.Recording, TrimKey = "0-10", Summary = "old", NotesJson = Notes });
        w.Db.SaveChanges();
        Assert.Empty(await Listed(w));
    }

    private static async Task<List<string>> Listed((AppDbContext Db, WorkSourceService Sources, WorkTrackerService Work, Guid Recording) w) =>
        Tasks(await w.Sources.RecordingItemsAsync(await Admin(w.Work), w.Recording, default));
}
