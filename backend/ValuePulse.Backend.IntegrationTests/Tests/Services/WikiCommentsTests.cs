using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Wiki page comments: mentions filtered by space access, no self-notification, follow rules, resolve and reopen, a passage edited away, and a person outside the space.</summary>
public class WikiCommentsTests
{
    private const long Co = 1, Owner = 1, Bea = 13, Ana = 15, Tom = 16;
    private const string Quote = "refunds take five days";

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly WikiComments _svc;
    private readonly long _page;

    public WikiCommentsTests()
    {
        foreach (var (id, name) in new[] { (Owner, "Olivia Owner"), (Bea, "Bea Business"), (Ana, "Ana Analyst"), (Tom, "Tom Teamlead") })
            _db.Users.Add(new UserDB { Id = id, CompanyId = Co, Name = name, Email = $"user{id}@example.test", Status = "active" });
        // a restricted space: the owner, Ana (viewer) and Tom (editor) can read it; Bea cannot
        var space = new WikiSpaceDb { CompanyId = Co, Name = "factory-test space", Visibility = "restricted", OwnerUserId = Owner };
        _db.WikiSpaces.Add(space);
        _db.SaveChanges();
        _db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = space.Id, UserId = Ana, Role = "viewer" });
        _db.WikiSpaceMembers.Add(new WikiSpaceMemberDb { SpaceId = space.Id, UserId = Tom, Role = "editor" });
        var page = new WikiPageDb { SpaceId = space.Id, Title = "Refunds", OwnerUserId = Owner, CreatedBy = Owner, ContentHtml = $"<p>Our policy: {Quote}.</p>", ContentText = $"Our policy: {Quote}." };
        _db.WikiPages.Add(page);
        _db.SaveChanges();
        _page = page.Id;
        _svc = new WikiComments(_db, new WikiService(_db, null!, NullLogger<WikiService>.Instance));
    }

    private Task<WikiComments.ListResult> Post(long who, string text, Guid? parent = null, string? quote = null) =>
        _svc.CreateAsync(Co, who, false, _page, new WikiComments.CreateInput { Text = text, ParentId = parent, Quote = quote }, default);
    private static async Task<WorkIqException> Refused(Func<Task> f) => await Assert.ThrowsAsync<WorkIqException>(f);
    private async Task<List<WikiNotificationDb>> Notes(long user) => await _db.WikiNotifications.AsNoTracking().Where(n => n.UserId == user).ToListAsync();

    [Fact]
    public async Task Mentioning_someone_who_cannot_read_the_space_is_refused_and_nothing_is_stored()
    {
        var e = await Refused(() => Post(Owner, "please look @Bea Business"));
        Assert.Equal(400, e.Status);
        Assert.Contains("Bea Business", e.Message);
        Assert.Empty(_db.WikiComments);
        Assert.Empty(await Notes(Bea));
    }

    [Fact]
    public async Task A_mention_notifies_the_reader_once_and_never_the_author()
    {
        var r = await Post(Owner, "thoughts @Ana Analyst?", quote: Quote);
        var mine = await Notes(Owner);
        var hers = await Notes(Ana);
        Assert.Empty(mine);
        var n = Assert.Single(hers);
        Assert.Equal("mention", n.Kind);
        Assert.Equal(r.Threads[0].Id, n.ThreadId);
        Assert.Equal(_page, n.PageId);
        Assert.Equal(Quote, r.Threads[0].Quote);
        Assert.False(r.Threads[0].AnchorLost);
        // she follows the page now
        Assert.True((await _svc.ListAsync(Co, Ana, false, _page, default)).Following);
    }

    [Fact]
    public async Task The_picker_lists_only_people_who_can_read_the_space()
    {
        var names = (await _svc.MentionableAsync(Co, Owner, false, _page, null, default)).Select(p => p.Id).ToList();
        Assert.Contains(Ana, names);
        Assert.DoesNotContain(Bea, names);
    }

    [Fact]
    public async Task A_reply_notifies_the_thread_author_and_repeats_fold_into_one_entry()
    {
        var thread = (await Post(Owner, "first")).Threads[0].Id;
        await Post(Ana, "second", thread);
        await Post(Ana, "third", thread);
        Assert.Empty(await Notes(Ana));
        var n = Assert.Single(await Notes(Owner));
        Assert.Equal("reply", n.Kind);
        Assert.Equal(2, n.Count);
    }

    [Fact]
    public async Task Unfollowing_stops_replies_and_updates_and_following_brings_back_one_update_entry()
    {
        var thread = (await Post(Ana, "my question")).Threads[0].Id;   // commenting follows
        await _svc.FollowAsync(Co, Ana, false, _page, false, default);
        await Post(Owner, "answer", thread);
        await _svc.PageSavedAsync(Co, Owner, _page, 0, default);
        Assert.Empty(await Notes(Ana));

        await _svc.FollowAsync(Co, Ana, false, _page, true, default);
        _db.WikiPages.First(p => p.Id == _page).Version = 2;
        await _db.SaveChangesAsync();
        await _svc.PageSavedAsync(Co, Owner, _page, 1, default);
        _db.WikiPages.First(p => p.Id == _page).Version = 3;
        await _db.SaveChangesAsync();
        await _svc.PageSavedAsync(Co, Owner, _page, 2, default);
        var n = Assert.Single(await Notes(Ana));
        Assert.Equal("update", n.Kind);
        Assert.Empty(await Notes(Owner));   // the saver is never told about their own save
    }

    [Fact]
    public async Task Every_save_path_of_the_wiki_service_tells_followers_once_and_not_the_saver()
    {
        var wiki = new WikiService(_db, null!, NullLogger<WikiService>.Instance);
        // an editor saving (the same call the editor route, restore, agents and code maps all make)
        await wiki.SavePageAsync(Co, Tom, false, _page, null, "<p>New policy text.</p>", null, null, null, null, false, default);
        var n = Assert.Single(await Notes(Owner));   // the owner follows their page by default
        Assert.Equal("update", n.Kind);
        Assert.Empty(await Notes(Tom));
        // a save that changes nothing makes no version and no entry
        await wiki.SavePageAsync(Co, Tom, false, _page, null, "<p>New policy text.</p>", null, null, null, null, false, default);
        Assert.Equal(1, Assert.Single(await Notes(Owner)).Count);
    }

    [Fact]
    public async Task The_anchor_offset_is_stored_and_returned_so_a_repeated_quote_can_be_told_apart()
    {
        var r = await _svc.CreateAsync(Co, Owner, false, _page, new WikiComments.CreateInput { Text = "second one", Quote = Quote, Prefix = "again", Suffix = "ok", Offset = 42 }, default);
        Assert.Equal(42, r.Threads[0].Offset);
        Assert.Equal("again", r.Threads[0].Prefix);
        var reply = await _svc.CreateAsync(Co, Ana, false, _page, new WikiComments.CreateInput { Text = "reply", ParentId = r.Threads[0].Id, Offset = 7 }, default);
        Assert.Equal(42, reply.Threads[0].Offset);   // replies never move the anchor
    }

    [Fact]
    public async Task Resolve_and_reopen_move_the_thread_between_the_lists()
    {
        var thread = (await Post(Owner, "done?")).Threads[0].Id;
        await _svc.ResolveAsync(Co, Ana, false, _page, thread, true, default);
        var l = await _svc.ListAsync(Co, Owner, false, _page, default);
        Assert.True(l.Threads[0].Resolved);
        Assert.Equal("Ana Analyst", l.Threads[0].ResolvedBy!.Name);
        await _svc.ResolveAsync(Co, Owner, false, _page, thread, false, default);
        Assert.False((await _svc.ListAsync(Co, Owner, false, _page, default)).Threads[0].Resolved);
    }

    [Fact]
    public async Task A_passage_edited_away_leaves_the_thread_open_with_its_quote_and_a_flag()
    {
        await Post(Owner, "check this", quote: Quote);
        var p = _db.WikiPages.First(x => x.Id == _page);
        p.ContentText = "Our policy was rewritten.";
        await _db.SaveChangesAsync();
        var t = (await _svc.ListAsync(Co, Ana, false, _page, default)).Threads.Single();
        Assert.True(t.AnchorLost);
        Assert.False(t.Resolved);
        Assert.Equal(Quote, t.Quote);
        await Post(Ana, "still replyable", t.Id);   // and it can still be replied to
    }

    [Fact]
    public async Task Someone_outside_the_space_is_refused_everywhere_and_sees_no_notifications()
    {
        var thread = (await Post(Owner, "hello @Ana Analyst")).Threads[0];
        var cid = thread.Comments[0].Id;
        Assert.Equal(404, (await Refused(() => _svc.ListAsync(Co, Bea, false, _page, default))).Status);
        Assert.Equal(404, (await Refused(() => Post(Bea, "let me in"))).Status);
        Assert.Equal(404, (await Refused(() => _svc.ReactAsync(Co, Bea, false, _page, cid, "👍", default))).Status);
        Assert.Equal(404, (await Refused(() => _svc.ResolveAsync(Co, Bea, false, _page, thread.Id, true, default))).Status);
        Assert.Equal(404, (await Refused(() => _svc.FollowAsync(Co, Bea, false, _page, true, default))).Status);
        Assert.Equal(404, (await Refused(() => _svc.MentionableAsync(Co, Bea, false, _page, null, default))).Status);
        Assert.Empty(await _db.WikiNotifications.Where(n => n.UserId == Bea).ToListAsync());
    }

    [Fact]
    public async Task Readers_may_comment_edit_and_delete_only_their_own_and_owners_may_delete_any()
    {
        var thread = (await Post(Ana, "a viewer comments")).Threads[0];   // Ana is a viewer
        var cid = thread.Comments[0].Id;
        Assert.Equal(403, (await Refused(() => _svc.EditAsync(Co, Owner, false, _page, cid, "hijack", default))).Status);
        Assert.Equal(403, (await Refused(() => _svc.DeleteAsync(Co, Tom, false, _page, cid, default))).Status);   // an editor who is not an owner
        await _svc.EditAsync(Co, Ana, false, _page, cid, "edited", default);
        Assert.NotNull((await _svc.ListAsync(Co, Ana, false, _page, default)).Threads[0].Comments[0].EditedAt);
        await _svc.DeleteAsync(Co, Owner, false, _page, cid, default);   // the page owner
        Assert.Empty((await _svc.ListAsync(Co, Owner, false, _page, default)).Threads);
        Assert.Equal(Owner, _db.WikiComments.Single(c => c.Id == cid).DeletedBy);
    }

    [Fact]
    public async Task Reactions_toggle_and_count()
    {
        var cid = (await Post(Owner, "react to me")).Threads[0].Comments[0].Id;
        await _svc.ReactAsync(Co, Ana, false, _page, cid, "👍", default);
        await _svc.ReactAsync(Co, Tom, false, _page, cid, "👍", default);
        var r = (await _svc.ListAsync(Co, Ana, false, _page, default)).Threads[0].Comments[0].Reactions.Single();
        Assert.Equal(2, r.Count);
        Assert.True(r.Mine);
        await _svc.ReactAsync(Co, Ana, false, _page, cid, "👍", default);
        Assert.Equal(1, (await _svc.ListAsync(Co, Ana, false, _page, default)).Threads[0].Comments[0].Reactions.Single().Count);
    }
}
