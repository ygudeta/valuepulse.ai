using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.Connectors;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Skipped (trimmed) minutes of a recording never reach PulseIQ cited answers or the attention list (A29).</summary>
public class RecordingTrimConsumersTests
{
    private const long Company = 5400, Owner = 5401;

    private static (AppDbContext Db, Guid Recording) World(string? notesJson = null)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new UserDB { Id = Owner, CompanyId = Company, Name = "Olive Owner", Email = "o@factory-test.local", Kind = "person", Status = "active" });
        var id = Guid.NewGuid();
        var segs = JsonSerializer.Serialize(new[]
        {
            new { start = 10.0, end = 20.0, text = "Welcome everyone." },
            new { start = 70.0, end = 80.0, text = "We decided the walrus launch moves to March 14." },   // inside the cut 60-120
            new { start = 100.0, end = 110.0, text = "Off the record, the walrus price is 99." },        // inside the cut
            new { start = 300.0, end = 310.0, text = "We decided the walrus launch event is in Lisbon." },
            new { start = 310.0, end = 320.0, text = "Thanks." },
        });
        db.CollabRecordings.Add(new CollabRecordingDb
        {
            Id = id, CompanyId = Company, UserId = Owner, MeetingId = Guid.NewGuid(), Title = "factory-test walrus sync", StartedAt = DateTime.UtcNow.AddHours(-2),
            Visibility = "private", Status = "ready", Transcript = segs, NotesJson = notesJson, CreatedDate = DateTime.UtcNow.AddHours(-1),
        });
        db.SaveChanges();
        return (db, id);
    }

    private static void Trim(AppDbContext db, Guid id, double start, double end, bool undone = false)
    {
        db.CollabRecordingTrims.Add(new CollabRecordingTrimDb { RecordingId = id, StartSeconds = start, EndSeconds = end, CreatedBy = Owner, UndoneAt = undone ? DateTime.UtcNow : null });
        db.SaveChanges();
    }

    private static CitedPassages Reader(AppDbContext db) => new(db,
        new CollabRecordingService(db, null!, null!, new ConfigurationBuilder().Build(), NullLogger<CollabRecordingService>.Instance),
        new CollabChatService(db, null!, null!, null!, null!), null);

    private static Task<PassageSet> Ask(AppDbContext db) =>
        Reader(db).ReadAsync("what did we decide about the walrus launch", CitedIntent.Decision, Company, Owner, false, default);

    [Fact]
    public async Task Untrimmed_recording_cites_every_matching_passage()
    {
        var (db, _) = World();
        var set = await Ask(db);
        var all = string.Join("\n", set.Items.Select(p => p.Text));
        Assert.Contains("March 14", all);
        Assert.Contains("Lisbon", all);
        Assert.Contains(set.Items, p => p.Kind == "recording" && p.Second == 70);
    }

    [Fact]
    public async Task Trimmed_recording_never_cites_a_passage_or_a_second_from_the_cut_range()
    {
        var (db, id) = World();
        Trim(db, id, 60, 120);
        var set = await Ask(db);
        var recs = set.Items.Where(p => p.Kind == "recording").ToList();
        Assert.NotEmpty(recs);
        var all = string.Join("\n", set.Items.Select(p => $"{p.Text} {p.Href}"));
        Assert.DoesNotContain("March 14", all);
        Assert.DoesNotContain("price is 99", all);
        Assert.Contains("Lisbon", all);
        Assert.All(recs, p => Assert.False(p.Second is >= 60 and < 120, $"cites second {p.Second}"));
        Assert.All(recs, p => Assert.DoesNotContain("&t=7", p.Href));
    }

    [Fact]
    public async Task An_undone_trim_cites_the_minutes_again()
    {
        var (db, id) = World();
        Trim(db, id, 60, 120, undone: true);
        var set = await Ask(db);
        Assert.Contains(set.Items, p => p.Text.Contains("March 14"));
    }

    private static readonly string Notes = JsonSerializer.Serialize(new
    {
        actionItems = new object[]
        {
            new { task = "Send the walrus budget", at = 95.4 },  // inside the cut
            new { task = "Book Lisbon", at = 305 },
        },
    });

    private static readonly string TrimmedNotes = JsonSerializer.Serialize(new { actionItems = new object[] { new { task = "Book Lisbon", at = 305 } } });

    [Fact]
    public async Task Attention_counts_every_action_item_of_an_untrimmed_recording()
    {
        var (db, _) = World(Notes);
        var item = Assert.Single(await AttentionService.MeetingNotesAsync(db, Owner, DateTime.UtcNow, default));
        Assert.StartsWith("2 action items", item.Detail);
    }

    [Fact]
    public async Task Attention_shows_nothing_for_a_trimmed_recording_until_its_trimmed_notes_are_written()
    {
        var (db, id) = World(Notes);
        Trim(db, id, 60, 120);
        Assert.Empty(await AttentionService.MeetingNotesAsync(db, Owner, DateTime.UtcNow, default));

        // notes written for other (older) trims are not used either
        db.CollabRecordingTrimSummaries.Add(new CollabRecordingTrimSummaryDb { RecordingId = id, TrimKey = "1-2", Summary = "old", NotesJson = Notes });
        db.SaveChanges();
        Assert.Empty(await AttentionService.MeetingNotesAsync(db, Owner, DateTime.UtcNow, default));
    }

    [Fact]
    public async Task Attention_counts_only_action_items_from_the_trimmed_notes()
    {
        var (db, id) = World(Notes);
        Trim(db, id, 60, 120);
        db.CollabRecordingTrimSummaries.Add(new CollabRecordingTrimSummaryDb
        {
            RecordingId = id, TrimKey = CollabTrims.Key(new List<CollabRange> { new(60, 120) }), Summary = "Lisbon.", NotesJson = TrimmedNotes,
        });
        db.SaveChanges();
        var item = Assert.Single(await AttentionService.MeetingNotesAsync(db, Owner, DateTime.UtcNow, default));
        Assert.StartsWith("1 action item ", item.Detail);
    }
}
