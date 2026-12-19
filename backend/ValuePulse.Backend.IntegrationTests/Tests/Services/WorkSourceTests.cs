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

/// <summary>Work items made from a recording's action items or a chat message: matching, duplicates, source visibility, previews.</summary>
public class WorkSourceTests
{
    private const long Company = 5200, Owner = 5201, Ana = 5202, Bea = 5203, Agent = 5204, HalHuman = 5205;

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

    private sealed class World
    {
        public readonly AppDbContext Db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public readonly WorkTrackerService Work;
        public readonly WorkSourceService Sources;
        public readonly Guid Recording = Guid.NewGuid(), PrivateChannel = Guid.NewGuid(), PublicChannel = Guid.NewGuid();
        public long Project;

        public World()
        {
            UserDB P(long id, string name, string kind = "person") => new() { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Kind = kind, Status = "active" };
            Db.Users.AddRange(P(Owner, "Olive Owner"), P(Ana, "Ana Analyst"), P(Bea, "Bea Business"), P(Agent, "Hal Helper (AI agent)", "service"), P(HalHuman, "Hal Human"));
            Db.CollabRecordings.Add(new CollabRecordingDb
            {
                Id = Recording, CompanyId = Company, UserId = Owner, Title = "factory-test planning meeting", StartedAt = new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc), Visibility = "private",
                NotesJson = JsonSerializer.Serialize(new
                {
                    actionItems = new object[]
                    {
                        new { task = "Send the budget", owner = "Ana Analyst", due = "2026-12-24", at = 95.4 },
                        new { task = "Review the agent report", owner = "Hal Helper", due = (string?)null, at = 130 },
                        new { task = "Book the venue", owner = "Zed Unknown", due = "sometime soon", at = 200 },
                        new { task = "Ask Hal about the rollout", owner = "Hal", due = "Friday", at = 250 },
                        new { task = "Send the budget", owner = "Ana Analyst", due = (string?)null, at = 300 },
                        new { task = "Plan the offsite", owner = (string?)null, due = (string?)null, at = 310 },
                    },
                }),
            });
            Db.CollabChannels.AddRange(
                new CollabChannelDb { Id = PrivateChannel, CompanyId = Company, Kind = "channel", Name = "factory-test private", Private = true },
                new CollabChannelDb { Id = PublicChannel, CompanyId = Company, Kind = "channel", Name = "factory-test", Private = false });
            Db.CollabChannelMembers.Add(new CollabChannelMemberDb { ChannelId = PrivateChannel, UserId = Owner });
            Db.SaveChanges();
            Work = new WorkTrackerService(Db, new Audit(Db), new NoTargets());
            Sources = new WorkSourceService(Db, Work, new CollabRecordingService(Db, null!, null!, new ConfigurationBuilder().Build(), NullLogger<CollabRecordingService>.Instance),
                new CollabChatService(Db, null!, null!, null!, null!));
        }

        public Task<WorkActor> As(long user, params string[] scopes) => Work.ActorAsync(Scopes(scopes), Company, user, false);
        public Task<WorkActor> Admin() => As(Owner, "work:read", "work:write", "work:admin");

        public async Task<long> ProjectAsync()
        {
            if (Project == 0) Project = Id(await Work.CreateProjectAsync(await Admin(), new ProjectInput("factory-test", "FT", null, null)));
            return Project;
        }

        public async Task<long> MessageAsync(Guid channel, string body)
        {
            var msg = new CollabMessageDb { ChannelId = channel, UserId = Owner, Body = body };
            Db.CollabMessages.Add(msg);
            await Db.SaveChangesAsync();
            return msg.Id;
        }
    }

    private static long Id(object o) => long.Parse(JsonSerializer.SerializeToElement(o).GetProperty("id").GetString()!);
    private static JsonElement Json(object o) => JsonSerializer.SerializeToElement(o, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    private static string Hash(string task) => WorkSourceService.HashOf(task);

    [Fact]
    public async Task Owner_names_are_matched_to_people_and_agents_and_never_guessed()
    {
        var w = new World();
        var rows = Json(await w.Sources.RecordingItemsAsync(await w.Admin(), w.Recording, default)).GetProperty("rows").EnumerateArray().ToList();

        Assert.Equal(5, rows.Count); // the same sentence twice is one action item
        JsonElement Row(string task) => rows.Single(r => r.GetProperty("task").GetString() == task);
        Assert.Equal(Ana.ToString(), Row("Send the budget").GetProperty("assigneeId").GetString());
        Assert.Equal("agent", Row("Review the agent report").GetProperty("assigneeKind").GetString());
        Assert.True(Row("Book the venue").GetProperty("ownerNotMatched").GetBoolean());
        Assert.Null(Row("Book the venue").GetProperty("assigneeId").GetString());
        Assert.True(Row("Ask Hal about the rollout").GetProperty("ownerNotMatched").GetBoolean()); // a person and an agent are both "Hal"
        Assert.False(Row("Plan the offsite").GetProperty("ownerNotMatched").GetBoolean());
        Assert.Equal("2026-12-24", Row("Send the budget").GetProperty("dueDate").GetString());
        Assert.True(Row("Book the venue").GetProperty("dueUnclear").GetBoolean());
        Assert.Equal("2026-12-18", Row("Ask Hal about the rollout").GetProperty("dueDate").GetString()); // the Friday after the meeting
    }

    [Theory]
    [InlineData("2026-12-24", "2026-12-24")]
    [InlineData("Dec 24", "2026-12-24")]
    [InlineData("24th December", "2026-12-24")]
    [InlineData("tomorrow", "2026-12-15")]
    [InlineData("next Monday", "2026-12-21")]
    [InlineData("soon", null)]
    [InlineData("end of the quarter", null)]
    [InlineData("", null)]
    public void Only_a_clear_due_date_is_read(string text, string? expected) =>
        Assert.Equal(expected, WorkSourceService.ParseDue(text, new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc)));

    [Fact]
    public async Task Nothing_is_created_by_reading_the_table_and_confirm_creates_only_the_checked_rows_once()
    {
        var w = new World();
        var admin = await w.Admin();
        var project = await w.ProjectAsync();
        await w.Sources.RecordingItemsAsync(admin, w.Recording, default);
        Assert.Empty(w.Db.WorkItems);

        var done = Json(await w.Sources.CreateFromRecordingAsync(admin, w.Recording, new RecordingItemsInput(new()
        {
            new SourceRow(Hash("Send the budget"), "factory-test Send the budget", project, Ana, "2026-12-24"),
            new SourceRow(Hash("Review the agent report"), null, project, Agent, null),
        }), default)).GetProperty("results");
        Assert.All(done.EnumerateArray(), r => Assert.True(r.GetProperty("ok").GetBoolean()));
        Assert.Equal(2, w.Db.WorkItems.Count());
        var budget = w.Db.WorkItems.Single(i => i.Title == "factory-test Send the budget");
        Assert.Equal(Ana, budget.AssigneeId);
        Assert.Equal(new DateTime(2026, 12, 24), budget.DueDate);
        Assert.Equal(Agent, w.Db.WorkItems.Single(i => i.Title == "Review the agent report").AssigneeId); // an AI agent can be assigned
        Assert.Contains(w.Db.WorkItemEvents, e => e.ItemId == budget.Id && e.Field == "source" && e.NewValue == "Created from meeting notes" && e.ActorId == Owner);

        // the table no longer offers them, and a second confirmation names the key and creates nothing
        var rows = Json(await w.Sources.RecordingItemsAsync(admin, w.Recording, default)).GetProperty("rows").EnumerateArray().ToList();
        Assert.Equal("FT-1", rows.Single(r => r.GetProperty("task").GetString() == "Send the budget").GetProperty("created").GetProperty("key").GetString());
        var again = Json(await w.Sources.CreateFromRecordingAsync(admin, w.Recording, new RecordingItemsInput(new() { new SourceRow(Hash("Send the budget"), null, project, null, null) }), default))
            .GetProperty("results")[0];
        Assert.False(again.GetProperty("ok").GetBoolean());
        Assert.Contains("Already created as FT-1", again.GetProperty("error").GetString());
        Assert.Equal(2, w.Db.WorkItems.Count());
    }

    [Fact]
    public async Task A_failed_row_keeps_the_others_and_can_be_tried_again()
    {
        var w = new World();
        var admin = await w.Admin();
        var project = await w.ProjectAsync();
        var done = Json(await w.Sources.CreateFromRecordingAsync(admin, w.Recording, new RecordingItemsInput(new()
        {
            new SourceRow(Hash("Send the budget"), null, project, 999999, null), // no such assignee
            new SourceRow(Hash("Plan the offsite"), null, project, null, null),
        }), default)).GetProperty("results");
        Assert.False(done[0].GetProperty("ok").GetBoolean());
        Assert.True(done[1].GetProperty("ok").GetBoolean());
        Assert.Single(w.Db.WorkItems);
        Assert.DoesNotContain(w.Db.WorkItemSources, s => s.ItemId == null); // the claim of the failed row was released
        var retry = Json(await w.Sources.CreateFromRecordingAsync(admin, w.Recording, new RecordingItemsInput(new() { new SourceRow(Hash("Send the budget"), null, project, Ana, null) }), default)).GetProperty("results")[0];
        Assert.True(retry.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task Someone_who_cannot_write_is_refused_and_recorded_and_someone_without_work_access_gets_nothing()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        w.Db.CollabRecordings.Single().Visibility = "company";
        await w.Db.SaveChangesAsync();

        var viewer = await w.As(Bea, "work:read");
        var refused = await Assert.ThrowsAsync<WorkTrackerException>(() => w.Sources.CreateFromRecordingAsync(viewer, w.Recording, new RecordingItemsInput(new() { new SourceRow(Hash("Plan the offsite"), null, project, null, null) }), default));
        Assert.Equal(403, refused.Status);
        Assert.Contains(w.Db.WorkItemEvents, e => e.Type == "denied" && e.ActorId == Bea);
        Assert.False(Json(await w.Sources.RecordingItemsAsync(viewer, w.Recording, default)).GetProperty("canCreate").GetBoolean());

        var nobody = await w.As(Bea);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkTrackerException>(() => w.Sources.RecordingItemsAsync(nobody, w.Recording, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkTrackerException>(() => w.Sources.CreateFromMessageAsync(nobody, 1, new MessageItemInput("x", null, project, null, null), default))).Status);
        Assert.Empty(w.Db.WorkItems);
    }

    [Fact]
    public async Task A_recording_nobody_shared_with_me_is_refused_like_the_recording_itself()
    {
        var w = new World();
        var project = await w.ProjectAsync();
        var other = await w.As(Ana, "work:read", "work:write");
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkTrackerException>(() => w.Sources.RecordingItemsAsync(other, w.Recording, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkTrackerException>(() => w.Sources.CreateFromRecordingAsync(other, w.Recording, new RecordingItemsInput(new() { new SourceRow(Hash("Plan the offsite"), null, project, null, null) }), default))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<WorkTrackerException>(() => w.Sources.RecordingItemsAsync(other, Guid.NewGuid(), default))).Status);
        Assert.Empty(w.Db.WorkItems);
    }

    [Fact]
    public async Task The_source_is_shown_only_to_people_who_may_open_it_and_is_checked_at_every_read()
    {
        var w = new World();
        var admin = await w.Admin();
        var project = await w.ProjectAsync();
        w.Db.CollabRecordings.Single().Visibility = "company";
        await w.Db.SaveChangesAsync();
        await w.Sources.CreateFromRecordingAsync(admin, w.Recording, new RecordingItemsInput(new() { new SourceRow(Hash("Send the budget"), null, project, null, null) }), default);
        var item = w.Db.WorkItems.Single().Id;
        var viewer = await w.As(Bea, "work:read");

        var shown = Json((await w.Sources.SourceOfAsync(viewer, item, default))!);
        Assert.Equal("From meeting factory-test planning meeting at 1:35", shown.GetProperty("label").GetString());
        Assert.Equal(95, shown.GetProperty("second").GetInt32());

        w.Db.CollabRecordings.Single().Visibility = "private"; // access revoked after the item was created
        await w.Db.SaveChangesAsync();
        Assert.Null(await w.Sources.SourceOfAsync(viewer, item, default));
        Assert.NotNull(await w.Sources.SourceOfAsync(admin, item, default));
    }

    [Fact]
    public async Task A_message_makes_one_item_with_a_card_and_a_private_channel_stays_private()
    {
        var w = new World();
        var admin = await w.Admin();
        var project = await w.ProjectAsync();
        var msg = await w.MessageAsync(w.PublicChannel, "Please fix the login page\nit fails on mobile");

        var form = Json(await w.Sources.MessageFormAsync(admin, msg, default));
        Assert.Equal("Please fix the login page", form.GetProperty("title").GetString());
        Assert.Contains("it fails on mobile", form.GetProperty("description").GetString());
        Assert.Empty(w.Db.WorkItems); // the form creates nothing

        var created = Json(await w.Sources.CreateFromMessageAsync(admin, msg, new MessageItemInput("factory-test login", "d", project, null, null), default)).GetProperty("created");
        Assert.Equal("FT-1", created.GetProperty("key").GetString());
        var second = await Assert.ThrowsAsync<WorkTrackerException>(() => w.Sources.CreateFromMessageAsync(admin, msg, new MessageItemInput("again", null, project, null, null), default));
        Assert.Equal(409, second.Status);
        Assert.Contains("FT-1", second.Message);
        Assert.Single(w.Db.WorkItems);
        Assert.Contains(w.Db.WorkItemEvents, e => e.Field == "source" && e.NewValue == "Created from a chat message");

        var card = Json(await w.Sources.ChatContextAsync(admin, w.PublicChannel, new() { msg }, default)).GetProperty("messages").GetProperty(msg.ToString()).GetProperty("card");
        Assert.Equal("FT-1", card.GetProperty("key").GetString());

        var hidden = await w.MessageAsync(w.PrivateChannel, "private plan");
        var ana = await w.As(Ana, "work:read", "work:write");
        Assert.Equal(404, (await Assert.ThrowsAsync<WorkTrackerException>(() => w.Sources.CreateFromMessageAsync(ana, hidden, new MessageItemInput("x", null, project, null, null), default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<WorkTrackerException>(() => w.Sources.ChatContextAsync(ana, w.PrivateChannel, new() { hidden }, default))).Status);
    }

    [Fact]
    public async Task A_typed_key_becomes_a_preview_only_for_a_reader_with_work_access_and_only_up_to_five()
    {
        var w = new World();
        var admin = await w.Admin();
        var project = await w.ProjectAsync();
        for (var i = 0; i < 7; i++) await w.Work.CreateAsync(admin, new ItemInput(project, $"factory-test item {i + 1}"));
        var deleted = Id(await w.Work.CreateAsync(admin, new ItemInput(project, "factory-test gone")));
        await w.Work.DeleteAsync(admin, deleted);

        var one = await w.MessageAsync(w.PublicChannel, "see FT-2 and FT-99 and ZZ-1 and FT-8");
        var many = await w.MessageAsync(w.PublicChannel, "FT-1 FT-2 FT-3 FT-4 FT-5 FT-6 FT-7");

        var seen = Json(await w.Sources.ChatContextAsync(admin, w.PublicChannel, new() { one, many }, default)).GetProperty("messages");
        var previews = seen.GetProperty(one.ToString()).GetProperty("previews").EnumerateArray().Select(p => p.GetProperty("key").GetString()).ToList();
        Assert.Equal(new[] { "FT-2" }, previews); // a missing key, a missing project and a deleted item stay plain text
        Assert.Equal(WorkSourceService.MaxPreviews, seen.GetProperty(many.ToString()).GetProperty("previews").GetArrayLength());

        var nobody = await w.As(Bea); // no work:read
        var none = Json(await w.Sources.ChatContextAsync(nobody, w.PublicChannel, new() { one, many }, default));
        Assert.Equal(0, none.GetProperty("messages").EnumerateObject().Count());
        Assert.False(none.GetProperty("canCreate").GetBoolean());
    }
}
