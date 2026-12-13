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
/// What a meeting with agents leaves in the audit log (who asked and who invited, names only, never the words of a
/// question), who gets into the meeting chat when invited late, and that a meeting without agents is left alone.
/// </summary>
public class CollabAgentAuditTrailTests
{
    private const long Company = 1, Owner = 2, Late = 3, NoWiki = 4, RelayId = 11, AgentRole = 5, PersonRole = 6, BareRole = 7;
    private static readonly Guid Meeting = Guid.NewGuid();

    private sealed record Row(long? User, string Action, string? Detail);

    private sealed class Audit : AccessEventLog
    {
        private readonly List<Row> _rows;
        public Audit(AppDbContext db, List<Row> rows) : base(db, null!, null!, NullLogger<AccessEventLog>.Instance) => _rows = rows;

        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            _rows.Add(new Row(userId, action, detail));
            return Task.CompletedTask;
        }
    }

    private readonly string _name = Guid.NewGuid().ToString();
    private readonly List<Row> _rows = new();
    private readonly ServiceProvider _services;

    public CollabAgentAuditTrailTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSignalR();
        _services = services.BuildServiceProvider();

        var (db, _, _) = Open();
        db.Roles.AddRange(
            new RoleDB { Id = AgentRole, CompanyId = Company, Name = "Agent · Comms", Status = "active", Note = "", Scopes = new() { ["collabiq"] = new() { "collabAccess" } } },
            new RoleDB { Id = PersonRole, CompanyId = Company, Name = "Analyst", Status = "active", Note = "", Scopes = new() { ["workiq"] = new() { "workiqAccess" } } },
            new RoleDB { Id = BareRole, CompanyId = Company, Name = "Guest", Status = "active", Note = "", Scopes = new() });
        db.Users.AddRange(
            new UserDB { Id = Owner, CompanyId = Company, Name = "Owner Person", Email = "owner@acme.test", Kind = "user", Status = "active", RoleId = PersonRole },
            new UserDB { Id = Late, CompanyId = Company, Name = "Lee Late", Email = "lee@acme.test", Kind = "user", Status = "active", RoleId = PersonRole },
            new UserDB { Id = NoWiki, CompanyId = Company, Name = "Nia Nowiki", Email = "nia@acme.test", Kind = "user", Status = "active", RoleId = BareRole },
            new UserDB { Id = RelayId, CompanyId = Company, Name = "Relay (AI agent)", Email = "vpc_relay@service.valuepulse.invalid", Kind = "service", Status = "active", RoleId = AgentRole });
        db.CollabMeetings.Add(new CollabMeetingDb
        {
            Id = Meeting, CompanyId = Company, OrganizerUserId = Owner, Title = "Standup", Room = "r", Uid = "u", Status = "scheduled",
            StartsAt = DateTime.UtcNow.AddMinutes(-1), EndsAt = DateTime.UtcNow.AddMinutes(30),
            Attendees = new() { new CollabAttendee { Email = "vpc_relay@service.valuepulse.invalid", Name = "Relay (AI agent)", Status = "accepted", Agent = true, AgentUserId = RelayId } },
        });
        db.SaveChanges();
    }

    private (AppDbContext Db, CollabChatService Chat, CollabAgentService Agents) Open()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_name).Options);
        var index = new CollabChatIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CollabChatIndexer>.Instance);
        var chat = new CollabChatService(db, _services.GetRequiredService<IHubContext<CollabHub>>(), null!, index, _services);
        return (db, chat, new CollabAgentService(db, chat, new Audit(db, _rows), _services, NullLogger<CollabAgentService>.Instance));
    }

    private async Task InviteAsync(params string[] emails)
    {
        var (db, _, _) = Open();
        var m = await db.CollabMeetings.SingleAsync(x => x.Id == Meeting);
        m.Attendees = m.Attendees.Concat(emails.Select(e => new CollabAttendee { Email = e })).ToList();
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_question_is_recorded_under_the_person_who_asked_without_its_words()
    {
        await Open().Agents.JoinForAsync(Company, Owner, Meeting, default);

        await Open().Agents.AskAsync(Company, Owner, Meeting, "@Relay what about the salary spreadsheet?", default);
        await Open().Agents.AskAsync(Company, Owner, Meeting, "@Relay delete the salary spreadsheet", default);

        _rows.Where(r => r.Action == "meeting.agent.ask").Should().HaveCount(2)
            .And.OnlyContain(r => r.User == Owner && r.Detail!.Contains("\"agent\":\"Relay (AI agent)\""));
        _rows.Should().Contain(r => r.Action == "meeting.agent.answer" && r.User == RelayId)
            .And.Contain(r => r.Action == "meeting.agent.refused" && r.User == RelayId);
        _rows.Should().OnlyContain(r => r.Detail != null && r.Detail.StartsWith("{\"_name\":\"Standup\"") && !r.Detail.Contains("salary"));
    }

    [Fact]
    public async Task An_accepted_invite_names_the_person_who_invited_the_agent()
    {
        await Open().Agents.AuditAcceptedAsync(Company, Owner, Meeting, "Standup", new[] { (RelayId, "Relay (AI agent)") }, default);

        _rows.Should().ContainSingle(r => r.Action == "meeting.agent.invite" && r.User == Owner);
        _rows.Should().ContainSingle(r => r.Action == "meeting.agent.accept" && r.User == RelayId && r.Detail == "{\"_name\":\"Standup\"}");
    }

    [Fact]
    public async Task Someone_invited_after_the_chat_was_made_gets_in()
    {
        var joined = await Open().Agents.JoinForAsync(Company, Owner, Meeting, default);
        var channel = (Guid)((dynamic)joined).GetType().GetProperty("channelId")!.GetValue((object)joined)!;
        await InviteAsync("lee@acme.test");

        await Open().Agents.JoinForAsync(Company, Late, Meeting, default);

        (await Open().Db.CollabChannelMembers.AnyAsync(x => x.ChannelId == channel && x.UserId == Late)).Should().BeTrue();
        await Open().Agents.AskAsync(Company, Late, Meeting, "@Relay what are you on?", default);
    }

    [Fact]
    public async Task A_late_guest_without_WorkIQ_does_not_see_the_agents_earlier_updates()
    {
        await Open().Agents.JoinForAsync(Company, Owner, Meeting, default);
        await InviteAsync("nia@acme.test");

        var act = () => Open().Agents.AskAsync(Company, NoWiki, Meeting, "@Relay what are you on?", default);

        (await act.Should().ThrowAsync<CollabException>()).Which.Message.Should().Contain("WorkIQ");
        (await Open().Db.CollabChannelMembers.AnyAsync(x => x.UserId == NoWiki)).Should().BeFalse();
    }

    [Fact]
    public async Task A_meeting_without_agents_gets_no_chat_and_no_audit_rows_from_them()
    {
        var (db, _, agents) = Open();
        var m = await db.CollabMeetings.SingleAsync(x => x.Id == Meeting);
        m.Attendees = new() { new CollabAttendee { Email = "lee@acme.test" } };
        await db.SaveChangesAsync();

        await agents.JoinForAsync(Company, Owner, Meeting, default);
        (await Open().Agents.JoinAllDueAsync(default)).Should().Be(0);

        (await Open().Db.CollabChannels.AnyAsync()).Should().BeFalse();
        _rows.Should().BeEmpty();
    }
}
