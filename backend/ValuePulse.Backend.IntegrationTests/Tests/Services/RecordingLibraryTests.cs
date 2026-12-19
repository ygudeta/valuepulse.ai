using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Recordings library: search across recordings the viewer may see, non-destructive trims, clips that never widen access.</summary>
public class RecordingLibraryTests
{
    private const long Company = 7100, Owner = 7101, Bea = 7102, Ana = 7103;

    private sealed class World
    {
        public readonly AppDbContext Db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public readonly Guid Shared = Guid.NewGuid(), Secret = Guid.NewGuid(), MeetingOnly = Guid.NewGuid(), Meeting = Guid.NewGuid();
        public const string SharedTranscript = "[{\"start\":5,\"end\":15,\"text\":\"Welcome to the pricing decision review.\"},{\"start\":20,\"end\":30,\"text\":\"The cut minute mentions the walrus budget.\"},{\"start\":40,\"end\":50,\"text\":\"Thanks everyone.\"}]";

        public World()
        {
            UserDB P(long id, string name) => new() { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Kind = "person", Status = "active" };
            Db.Users.AddRange(P(Owner, "Olive Owner"), P(Bea, "Bea Business"), P(Ana, "Ana Analyst"));
            Db.CollabMeetings.Add(new CollabMeetingDb { Id = Meeting, CompanyId = Company, OrganizerUserId = Owner, Title = "factory-test pricing sync", Room = "r", Uid = "u", StartsAt = DateTime.UtcNow.AddDays(-1), EndsAt = DateTime.UtcNow.AddDays(-1).AddHours(1) });
            Db.CollabRecordings.AddRange(
                new CollabRecordingDb
                {
                    Id = Shared, CompanyId = Company, UserId = Owner, Title = "factory-test pricing review", StartedAt = DateTime.UtcNow.AddDays(-1), DurationSeconds = 60,
                    Visibility = "company", Status = "uploaded", Transcript = SharedTranscript, Summary = "Summary mentions the walrus budget.",
                    NotesJson = "{\"summary\":\"Notes on the walrus budget\",\"decisions\":[\"Raise the pricing decision to 12\"],\"actionItems\":[{\"task\":\"Send the pricing decision memo\",\"at\":42}],\"chapters\":[]}",
                },
                new CollabRecordingDb { Id = Secret, CompanyId = Company, UserId = Owner, Title = "factory-test private pricing talk", StartedAt = DateTime.UtcNow.AddDays(-2), DurationSeconds = 60, Visibility = "private", Status = "uploaded", Transcript = "[{\"start\":3,\"end\":9,\"text\":\"Private pricing decision: layoffs.\"}]" },
                new CollabRecordingDb { Id = MeetingOnly, CompanyId = Company, UserId = Owner, MeetingId = Meeting, Title = "factory-test meeting pricing recording", StartedAt = DateTime.UtcNow.AddDays(-3), DurationSeconds = 60, Visibility = "private", Status = "uploaded", Transcript = "[{\"start\":3,\"end\":9,\"text\":\"Pricing decision for the meeting only.\"}]" });
            Db.CollabRecordingComments.Add(new CollabRecordingCommentDb { RecordingId = Shared, UserId = Owner, AtSeconds = 45, Body = "Remember the pricing decision here" });
            Db.SaveChanges();
        }

        public CollabRecordingService Service() => new(Db, null!, null!, new ConfigurationBuilder().Build(), NullLogger<CollabRecordingService>.Instance);
    }

    private static async Task<List<JsonElement>> ResultsAsync(object search)
    {
        var json = JsonSerializer.SerializeToElement(search, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return json.GetProperty("results").EnumerateArray().ToList();
    }

    [Fact]
    public async Task Owner_search_finds_title_transcript_notes_and_comment_hits_with_times()
    {
        var w = new World();
        var results = await ResultsAsync(await w.Service().SearchAsync(Company, Owner, "pricing decision", default));
        var shared = results.First(r => r.GetProperty("id").GetGuid() == w.Shared);
        var where = shared.GetProperty("hits").EnumerateArray().Select(h => h.GetProperty("where").GetString()).ToList();
        Assert.Contains("transcript", where);
        Assert.Contains("notes", where);
        Assert.Contains("comment", where);
        var line = shared.GetProperty("hits").EnumerateArray().First(h => h.GetProperty("where").GetString() == "transcript");
        Assert.Equal(5, line.GetProperty("at").GetDouble());
        Assert.Contains(results, r => r.GetProperty("id").GetGuid() == w.Secret);
    }

    [Fact]
    public async Task Title_only_hit_is_labelled_title()
    {
        var w = new World();
        var results = await ResultsAsync(await w.Service().SearchAsync(Company, Owner, "factory-test pricing review", default));
        var hit = results.Single().GetProperty("hits").EnumerateArray().Single();
        Assert.Equal("title", hit.GetProperty("where").GetString());
    }

    [Fact]
    public async Task Other_user_gets_no_hits_title_or_snippet_from_private_recordings_or_meetings_they_were_not_in()
    {
        var w = new World();
        var raw = JsonSerializer.Serialize(await w.Service().SearchAsync(Company, Bea, "pricing decision", default));
        var results = await ResultsAsync(await w.Service().SearchAsync(Company, Bea, "pricing decision", default));
        Assert.Single(results); // only the company-wide one
        Assert.Equal(w.Shared, results[0].GetProperty("id").GetGuid());
        Assert.DoesNotContain("layoffs", raw);
        Assert.DoesNotContain("private pricing talk", raw);
        Assert.DoesNotContain("meeting only", raw);
        // a term that exists only in a private recording finds nothing at all
        Assert.Empty(await ResultsAsync(await w.Service().SearchAsync(Company, Bea, "layoffs", default)));
    }

    [Fact]
    public async Task Direct_calls_by_a_user_without_access_are_refused()
    {
        var w = new World();
        var svc = w.Service();
        Assert.Equal(403, (await Assert.ThrowsAsync<CollabException>(() => svc.GetAsync(Company, Bea, w.Secret, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<CollabException>(() => svc.TrimsAsync(Company, Bea, w.Secret, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<CollabException>(() => svc.VideoAsync(Company, Bea, w.Secret, default))).Status);
        Assert.Equal(403, (await Assert.ThrowsAsync<CollabException>(() => svc.AddTrimAsync(Company, Bea, w.Secret, 1, 2, default))).Status);
        var clip = new CollabRecordingClipDb { Id = Guid.NewGuid(), RecordingId = w.Secret, StartSeconds = 3, EndSeconds = 9, CreatedBy = Owner };
        w.Db.CollabRecordingClips.Add(clip);
        w.Db.SaveChanges();
        Assert.Equal(403, (await Assert.ThrowsAsync<CollabException>(() => svc.GetClipAsync(Company, Bea, clip.Id, default))).Status);
        // the owner can read it; the clip never changes the recording's visibility
        var ok = JsonSerializer.Serialize(await svc.GetClipAsync(Company, Owner, clip.Id, default));
        Assert.Contains("Private pricing decision", ok);
        Assert.Equal("private", (await w.Db.CollabRecordings.FindAsync(w.Secret))!.Visibility);
    }

    [Fact]
    public async Task Only_the_owner_can_trim()
    {
        var w = new World();
        var ex = await Assert.ThrowsAsync<CollabException>(() => w.Service().AddTrimAsync(Company, Ana, w.Shared, 20, 30, default));
        Assert.Equal(403, ex.Status);
        Assert.Empty(w.Db.CollabRecordingTrims);
        await Assert.ThrowsAsync<CollabException>(() => w.Service().AddTrimAsync(Company, Owner, w.Shared, 30, 20, default));
    }

    [Fact]
    public async Task Trim_is_stored_as_a_range_only_and_text_in_the_cut_leaves_transcript_search_and_ask_input()
    {
        var w = new World();
        var svc = w.Service();
        var before = (await w.Db.CollabRecordings.FindAsync(w.Shared))!;
        var videoBefore = before.VideoFileId; var transcriptBefore = before.Transcript; var durationBefore = before.DurationSeconds;
        await svc.AddTrimAsync(Company, Owner, w.Shared, 18, 32, default);

        var after = (await w.Db.CollabRecordings.AsNoTracking().FirstAsync(r => r.Id == w.Shared));
        Assert.Equal(videoBefore, after.VideoFileId);
        Assert.Equal(transcriptBefore, after.Transcript); // the stored transcript is untouched
        Assert.Equal(durationBefore, after.DurationSeconds);
        var stored = Assert.Single(w.Db.CollabRecordingTrims);
        Assert.Equal((18d, 32d), (stored.StartSeconds, stored.EndSeconds));

        var detail = JsonSerializer.Serialize(await svc.GetAsync(Company, Owner, w.Shared, default));
        Assert.DoesNotContain("walrus", detail); // transcript, summary, notes and the original summary
        Assert.Contains("pricing decision review", detail);
        Assert.Empty(await ResultsAsync(await svc.SearchAsync(Company, Owner, "walrus", default)));
        Assert.DoesNotContain(await svc.TrimmedSegmentsAsync(after, default), s => s.Text.Contains("walrus"));
        // a comment inside the cut is hidden too
        await svc.AddTrimAsync(Company, Owner, w.Shared, 44, 46, default);
        Assert.DoesNotContain("Remember the pricing decision here", JsonSerializer.Serialize(await svc.GetAsync(Company, Owner, w.Shared, default)));
    }

    [Fact]
    public async Task Undo_brings_back_the_last_trim_and_restore_original_removes_all()
    {
        var w = new World();
        var svc = w.Service();
        await svc.AddTrimAsync(Company, Owner, w.Shared, 18, 32, default);
        await svc.AddTrimAsync(Company, Owner, w.Shared, 40, 50, default);
        await svc.UndoTrimAsync(Company, Owner, w.Shared, default);
        var cuts = await svc.CutsAsync(w.Shared, default);
        Assert.Equal(new CollabRange(18, 32), Assert.Single(cuts));
        Assert.Contains("Thanks everyone", JsonSerializer.Serialize(await svc.GetAsync(Company, Owner, w.Shared, default)));
        await svc.RestoreTrimsAsync(Company, Owner, w.Shared, default);
        Assert.Empty(await svc.CutsAsync(w.Shared, default));
        Assert.Contains("walrus", JsonSerializer.Serialize(await svc.SearchAsync(Company, Owner, "walrus", default)));
        Assert.Equal(2, w.Db.CollabRecordingTrims.Count()); // nothing was deleted, only marked undone
        Assert.All(w.Db.CollabRecordingTrims, t => Assert.NotNull(t.UndoneAt));
    }

    [Fact]
    public void Trim_rules_merge_ranges_and_drop_lines_that_touch_a_cut()
    {
        var merged = CollabTrims.Merge(new[] { new CollabRange(10, 20), new CollabRange(15, 30), new CollabRange(40, 50) });
        Assert.Equal(new[] { new CollabRange(10, 30), new CollabRange(40, 50) }, merged);
        var kept = CollabTrims.Apply(new() { new(0, 10, "a"), new(10, 20, "b"), new(25, 35, "c"), new(35, 40, "d") }, new() { new CollabRange(12, 30) });
        Assert.Equal(new[] { "a", "d" }, kept.Select(s => s.Text));
    }
}
