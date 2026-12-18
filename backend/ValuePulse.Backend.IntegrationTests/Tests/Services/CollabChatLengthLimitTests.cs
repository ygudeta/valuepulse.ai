using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>One message-length rule (8,000) for post, edit and file captions, and a 250-character cap on channel topics (S12181).</summary>
public class CollabChatLengthLimitTests
{
    private const long Company = 1, Owner = 2;
    private const string LimitText = "Messages are limited to 8,000 characters.";

    private readonly string _name = Guid.NewGuid().ToString();
    private readonly ServiceProvider _services;

    public CollabChatLengthLimitTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        _services = services.BuildServiceProvider();
        var db = Open().Db;
        db.Users.Add(new UserDB { Id = Owner, CompanyId = Company, Name = "Owner Person", Email = "owner@acme.test", Kind = "user", Status = "active" });
        db.SaveChanges();
    }

    private (AppDbContext Db, CollabChatService Chat) Open()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_name).Options);
        var index = new CollabChatIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CollabChatIndexer>.Instance);
        return (db, new CollabChatService(db, _services.GetRequiredService<IHubContext<CollabHub>>(), null!, index, _services));
    }

    private static string Text(int n) => new('y', n);

    private async Task<(CollabChatService Chat, Guid Channel, long MessageId)> ChannelWithMessageAsync()
    {
        var (db, chat) = Open();
        var created = await chat.CreateChannelAsync(Company, Owner, new CollabChannelInput { Name = "factory-test-" + Guid.NewGuid().ToString("N")[..8] }, default);
        var channel = (Guid)created.GetType().GetProperty("id")!.GetValue(created)!;
        await chat.PostAsync(Company, Owner, channel, new CollabPostInput { Body = "x" }, default);
        var id = (await db.CollabMessages.FirstAsync(m => m.ChannelId == channel && m.Body == "x")).Id;
        return (chat, channel, id);
    }

    private static async Task Refused(Func<Task> act, string message)
    {
        var ex = await act.Should().ThrowAsync<CollabException>();
        ex.Which.Status.Should().Be(400);
        ex.Which.Message.Should().Be(message);
    }

    private static IFormFile File() => new FormFile(new MemoryStream(Encoding.UTF8.GetBytes("hello")), 0, 5, "files", "a.txt");

    [Fact]
    public async Task Editing_to_more_than_8000_characters_is_refused_and_the_message_is_unchanged()
    {
        var (chat, _, id) = await ChannelWithMessageAsync();
        await Refused(() => chat.EditAsync(Company, Owner, id, Text(8001), false, default), LimitText);
        (await Open().Db.CollabMessages.FirstAsync(m => m.Id == id)).Body.Should().Be("x");
    }

    [Fact]
    public async Task Editing_to_exactly_8000_characters_works()
    {
        var (chat, _, id) = await ChannelWithMessageAsync();
        await chat.EditAsync(Company, Owner, id, Text(8000), false, default);
        (await Open().Db.CollabMessages.FirstAsync(m => m.Id == id)).Body.Should().HaveLength(8000);
    }

    [Fact]
    public async Task A_blank_edit_is_still_refused_and_posting_8001_characters_still_is()
    {
        var (chat, channel, id) = await ChannelWithMessageAsync();
        await Refused(() => chat.EditAsync(Company, Owner, id, "   ", false, default), "Write a message.");
        await Refused(() => chat.PostAsync(Company, Owner, channel, new CollabPostInput { Body = Text(8001) }, default), LimitText);
    }

    [Fact]
    public async Task Posting_files_with_a_caption_over_8000_characters_is_refused_and_posts_nothing()
    {
        var (chat, channel, _) = await ChannelWithMessageAsync();
        await Refused(() => chat.PostFilesAsync(Company, Owner, channel, Text(8001), null, new[] { File() }, default), LimitText);
        (await Open().Db.CollabMessages.CountAsync(m => m.ChannelId == channel)).Should().Be(1);
    }

    [Fact]
    public async Task A_file_caption_of_exactly_8000_characters_passes_the_length_check()
    {
        // the test has no file store (null), so saving the file fails after the length check; what matters is that the limit is not what refuses it
        var (chat, channel, _) = await ChannelWithMessageAsync();
        var thrown = await Record.ExceptionAsync(() => chat.PostFilesAsync(Company, Owner, channel, Text(8000), null, new[] { File() }, default));
        (thrown is CollabException c && c.Message == LimitText).Should().BeFalse();
    }

    [Fact]
    public async Task A_topic_over_250_characters_is_refused_on_create_and_update_and_250_or_empty_is_kept()
    {
        var (chat, channel, _) = await ChannelWithMessageAsync();
        await Refused(() => chat.CreateChannelAsync(Company, Owner, new CollabChannelInput { Name = "factory-test-topic", Topic = Text(251) }, default), "Topics are limited to 250 characters.");
        await Refused(() => chat.UpdateChannelAsync(Company, Owner, channel, new CollabChannelInput { Topic = Text(251) }, default), "Topics are limited to 250 characters.");
        await chat.UpdateChannelAsync(Company, Owner, channel, new CollabChannelInput { Topic = Text(250) }, default);
        (await Open().Db.CollabChannels.FirstAsync(c => c.Id == channel)).Topic.Should().HaveLength(250);
        await chat.UpdateChannelAsync(Company, Owner, channel, new CollabChannelInput { Topic = "" }, default);
        (await Open().Db.CollabChannels.FirstAsync(c => c.Id == channel)).Topic.Should().BeNull();
    }
}
