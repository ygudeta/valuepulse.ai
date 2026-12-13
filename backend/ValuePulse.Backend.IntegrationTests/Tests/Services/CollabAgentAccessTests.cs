using FluentAssertions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Who may bring agents into a meeting, which accounts may take part, and when work items from the wiki may be said
/// in the meeting chat. In-memory database; no language model, so answers are the plain ones.
/// </summary>
public class CollabAgentAccessTests
{
    private const long Company = 1, Owner = 2, Guest = 3, Stranger = 4, RelayId = 11, Other = 12;
    private const long StaffRole = 1, AgentRole = 5, NoWikiRole = 6;
    private const string RelayEmail = "vpc_relay@service.valuepulse.invalid";
    private static readonly Guid Meeting = Guid.NewGuid();

    private sealed class Audit : AccessEventLog
    {
        public Audit(AppDbContext db) : base(db, null!, null!, NullLogger<AccessEventLog>.Instance) { }

        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null) => Task.CompletedTask;
    }

    private readonly string _name = Guid.NewGuid().ToString();
    private readonly ServiceProvider _services;

    public CollabAgentAccessTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        _services = services.BuildServiceProvider();

        var db = Db();
        var both = new Dictionary<string, List<string>> { ["collabiq"] = new() { "collabAccess" }, ["workiq"] = new() { "workiqAccess" } };
        db.Roles.AddRange(
            new RoleDB { Id = StaffRole, CompanyId = Company, Name = "Staff", Status = "active", Note = "", Scopes = both },
            new RoleDB { Id = AgentRole, CompanyId = Company, Name = "Agent · Comms", Status = "active", Note = "", Scopes = new(both) },
            new RoleDB { Id = NoWikiRole, CompanyId = Company, Name = "Chat only", Status = "active", Note = "", Scopes = new() { ["collabiq"] = new() { "collabAccess" } } });
        db.Users.AddRange(
            new UserDB { Id = Owner, CompanyId = Company, Name = "Owner Person", Email = "owner@acme.test", Kind = "user", Status = "active", RoleId = StaffRole },
            new UserDB { Id = Guest, CompanyId = Company, Name = "Gil Guest", Email = "gil@acme.test", Kind = "user", Status = "active", RoleId = StaffRole },
            new UserDB { Id = Stranger, CompanyId = Company, Name = "Sam Stranger", Email = "sam@acme.test", Kind = "user", Status = "active", RoleId = StaffRole },
            new UserDB { Id = RelayId, CompanyId = Company, Name = "Relay (AI agent)", Email = RelayEmail, Kind = "service", Status = "active", RoleId = AgentRole });
        db.WikiSpaces.Add(new WikiSpaceDb { Id = 1, CompanyId = Company, Name = "AI factory", Visibility = "company", OwnerUserId = Owner });
        db.WikiPages.Add(new WikiPageDb { Id = 1, SpaceId = 1, Title = "W3 · Org chart dataset", OwnerUserId = RelayId, CreatedBy = RelayId, ContentText = "org chart hierarchy view" });
        db.CollabMeetings.Add(new CollabMeetingDb
        {
            Id = Meeting, CompanyId = Company, OrganizerUserId = Owner, Title = "Standup", Room = "r", Uid = "u", Status = "scheduled",
            StartsAt = DateTime.UtcNow.AddMinutes(-1), EndsAt = DateTime.UtcNow.AddMinutes(30),
            Attendees = new()
            {
                new CollabAttendee { Email = RelayEmail, Name = "Relay (AI agent)", Status = "accepted", Agent = true, AgentUserId = RelayId },
                new CollabAttendee { Email = "gil@acme.test", Name = "Gil Guest" },
            },
        });
        db.SaveChanges();
    }

    private AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_name).Options);

    private CollabAgentService Agents()
    {
        var db = Db();
        var index = new CollabChatIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CollabChatIndexer>.Instance);
        var chat = new CollabChatService(db, _services.GetRequiredService<IHubContext<CollabHub>>(), null!, index, _services);
        return new CollabAgentService(db, chat, new Audit(db), _services, NullLogger<CollabAgentService>.Instance);
    }

    private async Task<List<string>> Said(long agentId = RelayId) =>
        await Db().CollabMessages.Where(x => x.UserId == agentId).OrderBy(x => x.Id).Select(x => x.Body).ToListAsync();

    private void Change(Action<AppDbContext> change)
    {
        var db = Db();
        change(db);
        db.SaveChanges();
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("disabled")]
    [InlineData("suspended")]
    [InlineData("deleted")]
    public async Task An_agent_that_is_no_longer_active_is_not_offered_accepted_or_joined(string status)
    {
        Change(db => db.Users.Single(u => u.Id == RelayId).Status = status);

        System.Text.Json.JsonSerializer.Serialize(await Agents().ListAsync(Company, Owner, null, default)).Should().NotContain("Relay");
        var guests = new List<CollabAttendee> { new() { Email = RelayEmail } };
        (await Agents().PrepareAsync(Company, Owner, guests, default)).Should().BeEmpty();
        await Agents().JoinDueAsync(Company, Meeting, default);

        (await Said()).Should().BeEmpty();
    }

    [Fact]
    public async Task Inviting_fixes_the_agents_account_so_another_account_with_its_address_does_not_stand_in()
    {
        var guests = new List<CollabAttendee> { new() { Email = RelayEmail } };
        await Agents().PrepareAsync(Company, Owner, guests, default);
        guests[0].AgentUserId.Should().Be(RelayId);

        Change(db =>
        {
            db.Users.Single(u => u.Id == RelayId).Email = "moved@service.valuepulse.invalid";
            db.Users.Single(u => u.Id == RelayId).Status = "disabled";
            db.Users.Add(new UserDB { Id = Other, CompanyId = Company, Name = "Impostor (AI agent)", Email = RelayEmail, Kind = "service", Status = "active", RoleId = AgentRole });
        });
        await Agents().JoinDueAsync(Company, Meeting, default);

        (await Said(Other)).Should().BeEmpty();
    }

    [Fact]
    public async Task Only_the_organizer_or_someone_invited_can_bring_the_agents_in()
    {
        var act = () => Agents().JoinForAsync(Company, Stranger, Meeting, default);
        (await act.Should().ThrowAsync<CollabException>()).Which.Status.Should().Be(403);
        (await Said()).Should().BeEmpty();

        await Agents().JoinForAsync(Company, Guest, Meeting, default);
        (await Said()).Should().ContainSingle();
    }

    [Fact]
    public async Task With_wiki_access_all_round_the_status_and_answer_name_the_work_item()
    {
        await Agents().JoinDueAsync(Company, Meeting, default);
        await Agents().AskAsync(Company, Owner, Meeting, "@Relay what is left on the org chart?", default);

        var said = await Said();
        said.Should().HaveCount(2);
        said.Should().OnlyContain(x => x.Contains("W3 Org chart dataset"));
    }

    [Theory]
    [InlineData(RelayId)] // the agent's own role has no WorkIQ access
    [InlineData(Owner)]
    [InlineData(Guest)] // someone who reads the chat has none
    public async Task Without_wiki_access_no_work_item_is_said_and_the_agent_does_not_claim_to_have_none(long withoutAccess)
    {
        Change(db => db.Users.Single(u => u.Id == withoutAccess).RoleId = NoWikiRole);

        await Agents().JoinDueAsync(Company, Meeting, default);
        await Agents().AskAsync(Company, Owner, Meeting, "@Relay what is left on the org chart?", default);

        var said = await Said();
        said.Should().HaveCount(2);
        said.Should().OnlyContain(x => x.Contains("can't share my work items") && !x.Contains("Org chart dataset") && !x.Contains("no open work items"));
    }

    [Fact]
    public async Task An_agent_whose_role_lost_CollabIQ_access_no_longer_answers()
    {
        await Agents().JoinDueAsync(Company, Meeting, default);
        Change(db => db.Roles.Single(r => r.Id == AgentRole).Scopes = new() { ["workiq"] = new() { "workiqAccess" } });

        await Agents().AskAsync(Company, Owner, Meeting, "@Relay what is left on the org chart?", default);

        (await Said()).Should().ContainSingle();
    }
}
