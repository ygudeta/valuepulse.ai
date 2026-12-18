using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>GET /collab/org data: who is listed, the exact fields, and that reportsTo never leaves the company. In-memory database.</summary>
public class CollabOrgServiceTests
{
    private static AppDbContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static UserDB U(long id, long company, string name, string kind = "person", string status = "active", long? owner = null, string? dept = null, string? image = null) =>
        new() { Id = id, CompanyId = company, Name = name, Email = $"u{id}@x.test", Kind = kind, Status = status, OwnerId = owner, DepartmentId = dept, Image = image, RoleId = kind == "service" ? 2 : 1 };

    private static AppDbContext Seed()
    {
        var db = NewDb();
        db.Roles.AddRange(new RoleDB { Id = 1, CompanyId = 1, Name = "Member", Status = "active", Note = "", Scopes = new() }, new RoleDB { Id = 2, CompanyId = 1, Name = "Agent · Engineering", Status = "active", Note = "", Scopes = new() });
        db.Users.AddRange(
            U(1, 1, "Ada", dept: "d1", image: "http://img/ada.png"),
            U(2, 1, "Ben", owner: 1, dept: "unknown-id"),
            U(3, 1, "Gone", status: "inactive"),
            U(4, 1, "Support", kind: "support"),
            U(5, 1, "Synapse · Engineering (AI agent)", kind: "service"),
            U(6, 1, "CI job", kind: "service"),
            U(7, 2, "Other company person"),
            U(8, 1, "Stranger-owned", owner: 7),
            U(9, 1, "Inactive-owned", owner: 3));
        db.Companies.Add(new CompanyDB { Id = 1, Name = "c", Status = "active", Address = "", Note = "", Email = "", Phone = "", Departments = new() { new() { Id = "d1", Name = "Data" } } });
        db.ServicePrincipals.Add(new ServicePrincipalDB { UserId = 5, CompanyId = 1, ClientId = "c", Description = "<b>Reviews code</b>", OwnerUserId = 1 });
        db.SaveChanges();
        return db;
    }

    [Fact]
    public async Task Agent_reports_to_the_person_accountable_for_it_not_to_its_user_owner_field()
    {
        var db = NewDb();
        db.Roles.AddRange(new RoleDB { Id = 1, CompanyId = 1, Name = "Superadmin", Status = "active", Note = "", Scopes = new() }, new RoleDB { Id = 2, CompanyId = 1, Name = "Agent · Operations", Status = "active", Note = "", Scopes = new() });
        db.Users.AddRange(
            U(1, 1, "Owner"),
            U(10, 1, "Atlas · Factory Manager (AI agent)", kind: "service", owner: 11, dept: "ops"),  // user owner field differs: ignored for agents
            U(11, 1, "Tally · Finance (AI agent)", kind: "service", owner: 1, dept: "ops"),
            U(12, 1, "Loose · X (AI agent)", kind: "service", owner: 1));                              // accountable person outside the company: null
        db.Companies.Add(new CompanyDB { Id = 1, Name = "c", Status = "active", Address = "", Note = "", Email = "", Phone = "", Departments = new() { new() { Id = "ops", Name = "Operations" } } });
        db.ServicePrincipals.AddRange(
            new ServicePrincipalDB { UserId = 10, CompanyId = 1, ClientId = "a", OwnerUserId = 1 },
            new ServicePrincipalDB { UserId = 11, CompanyId = 1, ClientId = "b", OwnerUserId = 1 },
            new ServicePrincipalDB { UserId = 12, CompanyId = 1, ClientId = "c", OwnerUserId = 99 });
        db.SaveChanges();
        var org = await new CollabOrgService(db).OrgAsync(1, default);
        var atlas = org.Single(o => (long)o["id"]! == 10);
        atlas["reportsTo"].Should().Be(1L); // ServicePrincipal.OwnerUserId, not Users.OwnerId
        atlas["department"].Should().Be("Operations");
        atlas["directReports"].Should().Be(0);
        org.Single(o => (long)o["id"]! == 1)["directReports"].Should().Be(2);
        var tally = org.Single(o => (long)o["id"]! == 11);
        tally["reportsTo"].Should().Be(1L);
        tally.ContainsKey("accountable").Should().BeFalse();
        org.Single(o => (long)o["id"]! == 12)["reportsTo"].Should().BeNull();
    }

    private sealed class Profiles(Func<Dictionary<long, AgentProfileDoc>> rows) : IAgentProfileStore
    {
        public Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId) => Task.FromResult(rows());
        public Task SaveAsync(AgentProfileDoc profile) => throw new NotSupportedException("the org chart is read-only");
    }

    [Fact]
    public async Task Agent_department_comes_from_its_agent_profile()
    {
        var profiles = new Profiles(() => new() { [5] = new AgentProfileDoc { CompanyId = 1, UserId = 5, DepartmentId = "d1" } });
        var org = await new CollabOrgService(Seed(), profiles).OrgAsync(1, default);
        org.Single(o => (long)o["id"]! == 5)["department"].Should().Be("Data");
    }

    [Fact]
    public async Task Chart_still_lists_members_when_agent_profiles_are_unavailable()
    {
        var profiles = new Profiles(() => throw new InvalidOperationException("store down"));
        var org = await new CollabOrgService(Seed(), profiles).OrgAsync(1, default);
        org.Should().HaveCount(5);
    }

    [Fact]
    public async Task Lists_active_company_people_and_agents_only()
    {
        var org = await new CollabOrgService(Seed()).OrgAsync(1, default);
        org.Select(o => (long)o["id"]!).Should().BeEquivalentTo(new long[] { 1, 2, 5, 8, 9 });
        org.Single(o => (long)o["id"]! == 5)["kind"].Should().Be("agent");
        org.Single(o => (long)o["id"]! == 1)["kind"].Should().Be("person");
    }

    [Fact]
    public async Task Returns_only_the_listed_fields_and_description_for_agents_only()
    {
        var org = await new CollabOrgService(Seed()).OrgAsync(1, default);
        var fields = new[] { "id", "name", "kind", "roleName", "department", "picture", "reportsTo", "directReports" };
        org.Single(o => (long)o["id"]! == 1).Keys.Should().BeEquivalentTo(fields);
        org.Single(o => (long)o["id"]! == 5).Keys.Should().BeEquivalentTo(fields.Append("description"));
        org.Single(o => (long)o["id"]! == 5)["description"].Should().Be("<b>Reviews code</b>");
        org.Single(o => (long)o["id"]! == 1)["roleName"].Should().Be("Member");
        org.Single(o => (long)o["id"]! == 1)["department"].Should().Be("Data"); // the name, not the id
        org.Single(o => (long)o["id"]! == 2)["department"].Should().BeNull();   // unknown id is never sent
        org.Single(o => (long)o["id"]! == 5)["roleName"].Should().Be("Agent · Engineering");
    }

    [Fact]
    public async Task ReportsTo_uses_owner_for_people_and_accountable_person_for_agents_and_stays_in_company()
    {
        var org = await new CollabOrgService(Seed()).OrgAsync(1, default);
        object? R(long id) => org.Single(o => (long)o["id"]! == id)["reportsTo"];
        R(2).Should().Be(1L);
        R(5).Should().Be(1L); // an agent reports to the person accountable for it (ServicePrincipal.OwnerUserId)
        R(1).Should().BeNull();
        R(8).Should().BeNull(); // owner is in another company
        R(9).Should().BeNull(); // owner is inactive
    }

    [Fact]
    public async Task DirectReports_counts_active_same_company_members_reporting_to_each_member()
    {
        var org = await new CollabOrgService(Seed()).OrgAsync(1, default);
        object? D(long id) => org.Single(o => (long)o["id"]! == id)["directReports"];
        D(1).Should().Be(2);  // Ben and the Synapse agent
        D(2).Should().Be(0);
        D(5).Should().Be(0);
        D(8).Should().Be(0);
        D(9).Should().Be(0);
    }
}
