using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Cited answers: what is read for whom (A16), and what the composer keeps (A15).</summary>
public class CitedAnswerTests
{
    private const long Company = 6300, Owner = 6301, Bea = 6302;

    private sealed class World
    {
        public readonly AppDbContext Db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        public readonly Guid Meeting = Guid.NewGuid(), SecretRecording = Guid.NewGuid(), OpenRecording = Guid.NewGuid(), PrivateChannel = Guid.NewGuid(), PublicChannel = Guid.NewGuid(), MeetingChat = Guid.NewGuid();
        public readonly long SecretPage = 6310, OpenPage = 6311;

        public World()
        {
            UserDB P(long id, string name) => new() { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@factory-test.local", Kind = "person", Status = "active" };
            Db.Users.AddRange(P(Owner, "Olive Owner"), P(Bea, "Bea Business"));
            Db.CollabMeetings.Add(new CollabMeetingDb { Id = Meeting, CompanyId = Company, OrganizerUserId = Owner, Title = "factory-test planning meeting", Room = "r", Uid = "u", StartsAt = DateTime.UtcNow.AddDays(-1), EndsAt = DateTime.UtcNow.AddDays(-1).AddHours(1) });
            string Segs(string text) => JsonSerializer.Serialize(new[] { new { start = 10.0, end = 20.0, text = "Welcome everyone." }, new { start = 252.4, end = 260.0, text }, new { start = 260.0, end = 270.0, text = "Thanks." } });
            Db.CollabRecordings.AddRange(
                new CollabRecordingDb { Id = SecretRecording, CompanyId = Company, UserId = Owner, MeetingId = Meeting, Title = "factory-test planning meeting", StartedAt = DateTime.UtcNow.AddDays(-1), Visibility = "private", Transcript = Segs("We decided the zebra launch moves to March 14.") },
                new CollabRecordingDb { Id = OpenRecording, CompanyId = Company, UserId = Bea, Title = "factory-test open recording", StartedAt = DateTime.UtcNow.AddDays(-2), Visibility = "private", Transcript = Segs("We decided the otter budget is final.") });
            Db.CollabChannels.AddRange(
                new CollabChannelDb { Id = PrivateChannel, CompanyId = Company, Kind = "channel", Name = "factory-test-private", Private = true },
                new CollabChannelDb { Id = PublicChannel, CompanyId = Company, Kind = "channel", Name = "factory-test-launch", Private = false },
                new CollabChannelDb { Id = MeetingChat, CompanyId = Company, Kind = "meeting", Name = "factory-test planning meeting", Private = true, MeetingId = Meeting });
            Db.CollabChannelMembers.AddRange(
                new CollabChannelMemberDb { ChannelId = PrivateChannel, UserId = Owner },
                new CollabChannelMemberDb { ChannelId = MeetingChat, UserId = Owner },
                new CollabChannelMemberDb { ChannelId = PublicChannel, UserId = Bea, LastReadAt = DateTime.UtcNow.AddHours(-2) });
            Db.CollabMessages.AddRange(
                new CollabMessageDb { ChannelId = PrivateChannel, UserId = Owner, Body = "We decided the zebra launch is secret.", CreatedAt = DateTime.UtcNow.AddHours(-1) },
                new CollabMessageDb { ChannelId = MeetingChat, UserId = Owner, Body = "Agreed: the zebra budget is 5k.", CreatedAt = DateTime.UtcNow.AddHours(-1) },
                new CollabMessageDb { ChannelId = PublicChannel, UserId = Owner, Body = "Old news before Bea last read.", CreatedAt = DateTime.UtcNow.AddHours(-5) },
                new CollabMessageDb { ChannelId = PublicChannel, UserId = Owner, Body = "We decided the zebra press day is April 2.", CreatedAt = DateTime.UtcNow.AddHours(-1) });
            Db.WikiSpaces.AddRange(
                new WikiSpaceDb { Id = 1, CompanyId = Company, Name = "factory-test secret", Visibility = "restricted", OwnerUserId = Owner },
                new WikiSpaceDb { Id = 2, CompanyId = Company, Name = "factory-test open", Visibility = "company", OwnerUserId = Owner });
            Db.WikiPages.AddRange(
                new WikiPageDb { Id = SecretPage, SpaceId = 1, Title = "Secret plan", ContentText = "## Dates\nThe zebra launch is March 14.", CreatedBy = Owner, OwnerUserId = Owner },
                new WikiPageDb { Id = OpenPage, SpaceId = 2, Title = "Open plan", ContentText = "Intro\n## Budget\nThe zebra budget is approved.\n## Dates\nThe zebra press day is April 2.", CreatedBy = Owner, OwnerUserId = Owner });
            Db.SaveChanges();
        }

        public CitedPassages Reader() => new(Db,
            new CollabRecordingService(Db, null!, null!, new ConfigurationBuilder().Build(), NullLogger<CollabRecordingService>.Instance),
            new CollabChatService(Db, null!, null!, null!, null!),
            new WikiService(Db, null!, NullLogger<WikiService>.Instance));
    }

    [Fact]
    public async Task Asker_not_invited_reads_nothing_from_the_private_meeting_channel_or_wiki_space_and_is_told_only_that_some_were_unavailable()
    {
        var w = new World();
        var set = await w.Reader().ReadAsync("what did we decide about the zebra launch", CitedIntent.Decision, Company, Bea, true, default);
        var all = string.Join("\n", set.Items.Select(p => $"{p.Title} {p.Text} {p.Href} {p.SourceId}"));
        Assert.DoesNotContain("March 14", all);
        Assert.DoesNotContain("secret", all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("5k", all);
        Assert.DoesNotContain(w.SecretRecording.ToString(), all);
        Assert.DoesNotContain(w.PrivateChannel.ToString(), all);
        Assert.DoesNotContain("Secret plan", all);
        Assert.True(set.Dropped);
        // what Bea may read is still found (the public channel and the open page)
        Assert.Contains(set.Items, p => p.Kind == "message" && p.Text.Contains("April 2"));
        Assert.Contains(set.Items, p => p.Kind == "wiki" && p.Title == "Open plan" && p.Place == "section Dates");
    }

    [Fact]
    public async Task Owner_gets_recording_second_message_and_wiki_heading_places()
    {
        var w = new World();
        var set = await w.Reader().ReadAsync("what did we decide about the zebra launch", CitedIntent.Decision, Company, Owner, true, default);
        var rec = Assert.Single(set.Items, p => p.Kind == "recording");
        Assert.Equal(252, rec.Second);
        Assert.Contains("&t=252", rec.Href);
        Assert.Equal("at 4:12", rec.Place);
        Assert.All(set.Items.Where(p => p.Kind == "message"), p => Assert.Contains("&m=", p.Href));
        Assert.Contains(set.Items, p => p.Kind == "wiki" && p.Href == $"/workiq/wiki/page/{w.SecretPage}?h=0");
        Assert.False(set.Dropped);
    }

    [Fact]
    public async Task A_meeting_with_chat_but_no_transcript_is_marked_chat_only()
    {
        var w = new World();
        w.Db.CollabRecordings.Remove(await w.Db.CollabRecordings.FirstAsync(r => r.Id == w.SecretRecording));
        await w.Db.SaveChangesAsync();
        var set = await w.Reader().ReadAsync("what did we decide about the zebra budget", CitedIntent.Decision, Company, Owner, true, default);
        Assert.Contains("factory-test planning meeting", set.ChatOnly.Values);
    }

    [Fact]
    public async Task Missed_reads_only_messages_after_the_last_read_and_does_not_move_the_marker()
    {
        var w = new World();
        var before = (await w.Db.CollabChannelMembers.FirstAsync(m => m.UserId == Bea)).LastReadAt;
        var set = await w.Reader().ReadAsync("summarise what I missed in the factory-test launch channel", CitedIntent.Missed, Company, Bea, true, default);
        Assert.Contains(set.Items, p => p.Text.Contains("April 2"));
        Assert.DoesNotContain(set.Items, p => p.Text.Contains("Old news"));
        Assert.Equal(before, (await w.Db.CollabChannelMembers.FirstAsync(m => m.UserId == Bea)).LastReadAt);
    }

    [Theory]
    [InlineData("what did we decide about the launch date", CitedIntent.Decision)]
    [InlineData("what are my action items from this week", CitedIntent.Actions)]
    [InlineData("summarise what I missed in this channel", CitedIntent.Missed)]
    [InlineData("show me the revenue dashboard", CitedIntent.None)]
    [InlineData("which products cover churn", CitedIntent.None)]
    public void Only_questions_about_decisions_actions_or_missed_news_take_the_cited_path(string q, CitedIntent expected) =>
        Assert.Equal(expected, CitedPassages.Detect(q));

    // ------------------------------------------------------------------ the caller's own WorkIQ scope (A4, A16)

    private static System.Security.Claims.ClaimsPrincipal Caller(params string[] scopes) =>
        new(new System.Security.Claims.ClaimsIdentity(scopes.Select(v => new System.Security.Claims.Claim("scope", v)).Append(new System.Security.Claims.Claim("user_id", Owner.ToString())), "Bearer"));

    private static EverythingResults FileAndMailHits()
    {
        var file = new EverythingHit { Kind = "presentation", Id = "f1", Name = "factory-test zebra deck" };
        // the hit's search document is internal to the API assembly: set its WorkIQ file id the way the index does
        typeof(EverythingHit).GetProperty("Doc", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(file, new ValuePulse.Backend.Connectors.VectorDB.UniversalSearchDocument { AdditionalPayload = new() { ["workiq_file_id"] = Guid.NewGuid().ToString() } });
        var mail = new EverythingHit { Kind = "email", Id = "m1", Name = "factory-test zebra mail", Snippet = "The zebra launch is March 14.", Route = "/collab/mail?m=1" };
        var r = new EverythingResults();
        r.Groups.Add(("files", "Files", new List<EverythingHit> { file }));
        r.Groups.Add(("mail", "Mail", new List<EverythingHit> { mail }));
        return r;
    }

    [Fact]
    public async Task Mail_with_an_empty_preview_is_cited_by_subject_and_sender()
    {
        var mail = new EverythingHit { Kind = "email", Id = "m2", Name = "factory-test zebra launch by mail", Subtitle = "Email from Ana · Dec 1", Snippet = "", Route = "/collab/mail?uid=2" };
        var r = new EverythingResults();
        r.Groups.Add(("mail", "Mail", new List<EverythingHit> { mail }));
        var list = await CitedPassages.FromSearchAsync(Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(new Microsoft.Extensions.DependencyInjection.ServiceCollection()), r, new[] { "zebra" }, Company, Owner, false, default);
        var p = Assert.Single(list);
        Assert.Equal("mail", p.Kind);
        Assert.Contains("Email from Ana", p.Text);
    }

    [Fact]
    public async Task Caller_without_the_workiq_scope_gets_no_wiki_or_file_passages()
    {
        var w = new World();
        foreach (var caller in new[] { Caller("pulseiq:pulseiqAccess", "collabiq:collabiqAccess"), null })
        {
            var workIq = CitedPassages.MayReadWorkIq(caller);
            Assert.False(workIq); // fail closed, also when there is no caller at all
            var set = await w.Reader().ReadAsync("what did we decide about the zebra launch", CitedIntent.Decision, Company, Owner, workIq, default);
            Assert.DoesNotContain(set.Items, p => p.Kind == "wiki");
            Assert.Contains(set.Items, p => p.Kind == "recording"); // the rest of the answer still reads
            // files are never opened: the empty service provider would throw if WorkIQ were asked for one
            var more = await CitedPassages.FromSearchAsync(Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(new Microsoft.Extensions.DependencyInjection.ServiceCollection()), FileAndMailHits(), new[] { "zebra" }, Company, Owner, workIq, default);
            Assert.DoesNotContain(more, p => p.Kind == "file");
            Assert.Single(more, p => p.Kind == "mail"); // the asker's own mail is not a WorkIQ source
        }
    }

    [Fact]
    public async Task Caller_with_the_workiq_scope_gets_wiki_passages_at_their_heading()
    {
        var w = new World();
        var workIq = CitedPassages.MayReadWorkIq(Caller("workiq:workiqAccess", "workiq:workiqFileCreate"));
        Assert.True(workIq);
        var set = await w.Reader().ReadAsync("what did we decide about the zebra launch", CitedIntent.Decision, Company, Owner, workIq, default);
        Assert.Contains(set.Items, p => p.Kind == "wiki" && p.Href == $"/workiq/wiki/page/{w.SecretPage}?h=0");
    }

    [Fact]
    public async Task The_page_about_the_topic_is_read_even_when_newer_pages_only_mention_one_of_its_words()
    {
        var w = new World();
        // ten newer pages that only say "update" (which contains "date") used to fill the eight wiki places first
        for (var i = 0; i < 10; i++)
            w.Db.WikiPages.Add(new WikiPageDb { Id = 6400 + i, SpaceId = 2, Title = $"factory-test changelog {i}", ContentText = $"## Notes\nWe shipped update {i} of the importer.", CreatedBy = Owner, OwnerUserId = Owner, UpdatedDate = DateTime.UtcNow.AddMinutes(-i) });
        w.Db.WikiPages.Add(new WikiPageDb { Id = 6420, SpaceId = 2, Title = "factory-test launch plan", ContentText = "Plan.\n## Overview\nPlan for the Quokka launch.\n## Dates\nThe Quokka launch date is March 14 2027.", CreatedBy = Owner, OwnerUserId = Owner, UpdatedDate = DateTime.UtcNow.AddDays(-3) });
        await w.Db.SaveChangesAsync();
        var set = await w.Reader().ReadAsync("what did we decide about the launch date", CitedIntent.Decision, Company, Owner, true, default);
        Assert.Contains(set.Items, p => p.Kind == "wiki" && p.Href == "/workiq/wiki/page/6420?h=1" && p.Text.Contains("March 14 2027"));
        Assert.True(CitedPassages.Relevance("The Quokka launch date is March 14", new[] { "launch", "date" }) > CitedPassages.Relevance("We shipped an update", new[] { "launch", "date" }));
    }

    [Fact]
    public void Files_and_mail_read_last_keep_their_share_when_chat_and_wiki_fill_the_passages()
    {
        Passage P(string kind, int i) => new(0, kind, $"{kind} {i}", "", null, $"text {i}", $"/{kind}/{i}", i.ToString(), null, null, null);
        var found = Enumerable.Range(0, 20).Select(i => P("message", i)).Concat(Enumerable.Range(0, 15).Select(i => P("wiki", i)))
            .Concat(Enumerable.Range(0, 2).Select(i => P("file", i))).Append(P("mail", 0)).ToList();
        var set = new PassageSet();
        CitedPassages.Add(set, found);
        Assert.Equal(CitedPassages.MaxPassages, set.Items.Count);
        Assert.Equal(2, set.Items.Count(p => p.Kind == "file"));
        Assert.Single(set.Items, p => p.Kind == "mail");
        Assert.Equal(Enumerable.Range(1, set.Items.Count), set.Items.Select(p => p.N)); // numbered in order, no gaps
        // fewer than the limit: everything, in the order found
        var few = CitedPassages.Share(found.Take(5).ToList(), CitedPassages.MaxPassages);
        Assert.Equal(found.Take(5), few);
    }

    [Theory]
    [InlineData("summarise what I missed in the factory-test-launch channel", "connectors", true)]
    [InlineData("what did the central bank decide about rates", "web", false)]
    [InlineData("what are my action items from this week", "general", true)]
    [InlineData("what did we decide about the launch date", "enterprise", false)]
    [InlineData("what did we decide about the launch date", "product", false)]
    [InlineData("show my open Jira tickets", "connectors", false)]
    public void Questions_about_decisions_actions_or_missed_news_take_the_cited_answer_instead_of_another_source(string q, string target, bool expected) =>
        Assert.Equal(expected, CitedPassages.TakesCitedAnswer(q, new List<string> { target }));

    // ------------------------------------------------------------------ the composer (A15)

    private static List<Passage> Passages(int n) =>
        Enumerable.Range(1, n).Select(i => new Passage(i, "recording", "Meeting", $"at {i}:00", null, $"text {i}", $"/collab/recordings?r={i}&t={i}", Guid.NewGuid().ToString(), i, null, null)).ToList();

    [Fact]
    public void Every_kept_statement_has_a_citation_that_exists_and_uncited_ones_are_removed()
    {
        var json = """
        {"decisions":[
           {"text":"Launch moves to March 14.","owner":"Olive","date":"2026-12-24","cites":[3]},
           {"text":"No citation at all.","cites":[]},
           {"text":"Cites a source that does not exist.","cites":[9]}],
         "actions":[{"text":"Send the budget","owner":"unknown","date":null,"cites":[1,3]}]}
        """;
        var a = CitedComposer.Check(json, Passages(3));
        var d = Assert.Single(a.Decisions);
        Assert.Equal("Launch moves to March 14.", d.Text);
        Assert.All(a.Decisions.Concat(a.Actions), l => Assert.NotEmpty(l.Cites));
        Assert.All(a.Decisions.Concat(a.Actions).SelectMany(l => l.Cites), n => Assert.Contains(a.Sources, s => s.N == n));
        Assert.Null(a.Actions[0].Owner); // "unknown" is not an owner
        Assert.Null(a.Actions[0].Date);
    }

    [Fact]
    public void Citations_are_numbered_again_after_filtering_so_no_gap_hints_at_a_hidden_source()
    {
        var json = """{"decisions":[{"text":"Only this one.","cites":[7]}],"actions":[]}""";
        var a = CitedComposer.Check(json, Passages(8));
        Assert.Equal(new[] { 1 }, a.Decisions[0].Cites);
        var s = Assert.Single(a.Sources);
        Assert.Equal(1, s.N);
        Assert.Equal("text 7", s.Text); // the stored text, not the model's words
        Assert.DoesNotContain("[7]", CitedComposer.Render(a, false, new List<string>()));
    }

    [Fact]
    public void Decisions_and_actions_stay_apart_and_missing_owner_and_date_read_not_stated()
    {
        var json = """
        {"decisions":[{"text":"Send the budget","cites":[1]},{"text":"Ship in March","cites":[1]}],
         "actions":[{"text":"Send the budget","owner":null,"date":null,"cites":[2]}]}
        """;
        var a = CitedComposer.Check(json, Passages(2));
        Assert.Equal("Ship in March", Assert.Single(a.Decisions).Text);
        Assert.Equal("Send the budget", Assert.Single(a.Actions).Text);
        var html = CitedComposer.Render(a, false, new List<string>());
        Assert.Contains("Owner: not stated in the sources · Date: not stated in the sources", html);
        Assert.True(html.IndexOf("data-cited-section=\"decisions\"", StringComparison.Ordinal) < html.IndexOf("data-cited-section=\"actions\"", StringComparison.Ordinal));
        Assert.DoesNotContain("<script", html);
    }

    [Fact]
    public void Nothing_found_says_so_and_invents_nothing_and_the_unavailable_line_is_fixed_text()
    {
        var a = CitedComposer.Check("not json at all", Passages(2));
        Assert.True(a.Empty);
        var html = CitedComposer.Render(a, true, new List<string>());
        Assert.Contains(System.Net.WebUtility.HtmlEncode(CitedComposer.NotFound), html);
        Assert.Contains(System.Net.WebUtility.HtmlEncode(CitedComposer.NotAvailable), html);
    }

    [Fact]
    public void Slides_and_pdf_pages_are_the_place_of_a_file_citation()
    {
        var deck = CitedPassages.FileSections("f1", "plan.pptx", "Slide 1\nIntro\nSlide 2\nThe zebra launch is March 14\n", new[] { "zebra" });
        var s = Assert.Single(deck);
        Assert.Equal("slide 2", s.Place);
        Assert.EndsWith("?slide=1", s.Href);
        var pdf = CitedPassages.FileSections("f2", "plan.pdf", "cover page\nthe zebra budget\n", new[] { "zebra" });
        Assert.Equal("page 2", Assert.Single(pdf).Place);
    }
}
