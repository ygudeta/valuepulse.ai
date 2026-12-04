using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.EntraId;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Automatic identity management for Entra ID, against an in-memory directory.</summary>
public class EntraDirectorySyncTests
{
    private const string TenantA = "11111111-1111-1111-1111-111111111111";
    private const string TenantB = "22222222-2222-2222-2222-222222222222";
    private const long CoA = 1, CoB = 2;

    private static string Oid(int n) => $"00000000-0000-0000-0000-{n:000000000000}";
    private static string Gid(int n) => $"99999999-0000-0000-0000-{n:000000000000}";

    // ------------------------------------------------------------------ fakes

    /// <summary>One tenant's users and groups; groups hold user and group ids (nesting).</summary>
    private sealed class FakeDirectory : IEntraDirectory
    {
        public readonly Dictionary<string, Dictionary<string, EntraUser>> Users = new();
        public readonly Dictionary<string, Dictionary<string, (string Name, List<string> Members)>> Groups = new();
        public readonly HashSet<string> ChangedGroups = new();
        public readonly List<EntraUserChange> UserChanges = new();
        public readonly List<string> TenantsCalled = new();
        public bool Configured => true;
        public string? ClientId => "client";

        public void AddUser(string tenant, string oid, string name, string email, bool enabled = true) =>
            (Users.TryGetValue(tenant, out var u) ? u : Users[tenant] = new())[oid] = new EntraUser(oid, name, email, email, enabled);
        public void AddGroup(string tenant, string gid, string name, params string[] members) =>
            (Groups.TryGetValue(tenant, out var g) ? g : Groups[tenant] = new())[gid] = (name, members.ToList());

        private Dictionary<string, (string Name, List<string> Members)> G(string t) { TenantsCalled.Add(t); return Groups.TryGetValue(t, out var g) ? g : new(); }
        private Dictionary<string, EntraUser> U(string t) { TenantsCalled.Add(t); return Users.TryGetValue(t, out var u) ? u : new(); }

        public Task<IReadOnlyList<EntraUser>> SearchUsersAsync(string tenantId, string query, int top = 10, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<EntraUser>>(U(tenantId).Values.Where(u => u.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList());
        public Task<IReadOnlyList<EntraGroup>> SearchGroupsAsync(string tenantId, string query, int top = 10, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<EntraGroup>>(G(tenantId).Where(g => g.Value.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).Select(g => new EntraGroup(g.Key, g.Value.Name)).ToList());
        public Task<EntraUser?> GetUserAsync(string tenantId, string userId, CancellationToken ct = default) =>
            Task.FromResult(U(tenantId).GetValueOrDefault(userId));
        public Task<EntraGroup?> GetGroupAsync(string tenantId, string groupId, CancellationToken ct = default) =>
            Task.FromResult(G(tenantId).TryGetValue(groupId, out var g) ? new EntraGroup(groupId, g.Name) : null);
        public Task<bool?> IsAccountEnabledAsync(string tenantId, string userId, CancellationToken ct = default) =>
            Task.FromResult(U(tenantId).TryGetValue(userId, out var u) ? u.AccountEnabled : (bool?)null);

        public Task<IReadOnlyList<string>> TransitiveGroupsOfUserAsync(string tenantId, string userId, CancellationToken ct = default)
        {
            var groups = G(tenantId);
            var found = new HashSet<string>();
            var frontier = new Queue<string>(new[] { userId });
            while (frontier.Count > 0)
            {
                var id = frontier.Dequeue();
                foreach (var g in groups.Where(g => g.Value.Members.Contains(id)).Select(g => g.Key))
                    if (found.Add(g)) frontier.Enqueue(g);
            }
            return Task.FromResult<IReadOnlyList<string>>(found.ToList());
        }

        public Task<EntraGroupMembers> TransitiveMembersAsync(string tenantId, string groupId, CancellationToken ct = default)
        {
            var groups = G(tenantId); var users = U(tenantId);
            var u = new List<EntraUser>(); var nested = new List<string>();
            var seen = new HashSet<string> { groupId };
            var frontier = new Queue<string>(new[] { groupId });
            while (frontier.Count > 0)
                foreach (var m in groups.GetValueOrDefault(frontier.Dequeue()).Members ?? new())
                {
                    if (groups.ContainsKey(m)) { if (seen.Add(m)) { nested.Add(m); frontier.Enqueue(m); } }
                    else if (users.TryGetValue(m, out var user) && u.All(x => x.Id != m)) u.Add(user);
                }
            return Task.FromResult(new EntraGroupMembers(u, nested));
        }

        public Task<EntraGroupDelta> GroupDeltaAsync(string tenantId, IReadOnlyCollection<string> groupIds, string? deltaLink, CancellationToken ct = default)
        {
            TenantsCalled.Add(tenantId);
            var changed = deltaLink == null ? groupIds.ToList() : groupIds.Where(ChangedGroups.Contains).ToList();
            ChangedGroups.Clear();
            return Task.FromResult(new EntraGroupDelta(changed.Select(g => new EntraGroupChange(g, null, false)).ToList(), "https://graph.microsoft.com/delta/groups"));
        }

        public Task<EntraUserDelta> UserDeltaAsync(string tenantId, string? deltaLink, CancellationToken ct = default)
        {
            var changes = deltaLink == null ? U(tenantId).Values.Select(u => new EntraUserChange(u.Id, u.AccountEnabled, false)).ToList() : UserChanges.ToList();
            UserChanges.Clear();
            return Task.FromResult(new EntraUserDelta(changes, "https://graph.microsoft.com/delta/users"));
        }

        public Task VerifyAsync(string tenantId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeStore : IDirectoryStateStore
    {
        public readonly Dictionary<long, EntraDirectoryState> States = new();
        public readonly Dictionary<long, List<AccessTeamDoc>> Teams = new();
        public int TeamSaves;
        public Task<EntraDirectoryState?> GetAsync(long companyId) => Task.FromResult(States.GetValueOrDefault(companyId));
        public Task SaveAsync(long companyId, Action<EntraDirectoryState> change, string? by = null)
        {
            change(States.TryGetValue(companyId, out var s) ? s : States[companyId] = new EntraDirectoryState());
            return Task.CompletedTask;
        }
        public Task<List<long>> ConnectedCompaniesAsync() => Task.FromResult(States.Where(s => s.Value.Connected).Select(s => s.Key).ToList());
        public Task<List<AccessTeamDoc>> TeamsAsync(long companyId) => Task.FromResult((Teams.GetValueOrDefault(companyId) ?? new()).ToList());
        public Task SaveTeamAsync(AccessTeamDoc team)
        {
            TeamSaves++;
            var list = Teams[team.CompanyId];
            list[list.FindIndex(t => t.Key == team.Key)] = team;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeLockout : IDirectoryLockoutCheck
    {
        public bool LocksOut;
        public Task<bool> LocksOutAsync(long companyId, List<AccessTeamDoc> teamsAfter) => Task.FromResult(LocksOut);
    }

    private sealed class FakeAudit : IDirectoryAudit
    {
        public readonly List<(long Company, string Kind, string Id, string Action, string? Detail)> Events = new();
        public Task WriteAsync(long companyId, string kind, string resourceId, string action, string? detail, long? actorUserId = null, string via = EntraGroupLink.Source)
        {
            Events.Add((companyId, kind, resourceId, action, detail));
            return Task.CompletedTask;
        }
    }

    private sealed class World
    {
        public required AppDbContext Db { get; init; }
        public FakeDirectory Dir { get; } = new();
        public FakeStore Store { get; } = new();
        public FakeLockout Lockout { get; } = new();
        public FakeAudit Audit { get; } = new();
        public EntraDirectorySync Sync => new(Db, Dir, Store, Lockout, Audit, NullLogger<EntraDirectorySync>.Instance);

        public UserDB Person(long company, string name, string email, string? tenant = null, string? oid = null)
        {
            var u = new UserDB { CompanyId = company, Name = name, Email = email, Status = "active", RoleId = 1, Kind = "person" };
            Db.Users.Add(u);
            Db.SaveChanges();
            if (tenant != null && oid != null)
            {
                Db.UserExternalLogins.Add(new UserExternalLoginDB { UserId = u.Id, Provider = AuthProviders.Microsoft, ProviderKey = EntraDirectorySync.LinkKey(tenant, oid) });
                Db.SaveChanges();
            }
            return u;
        }

        public AccessTeamDoc Team(long company, string key, params string[] linkedGroups)
        {
            var t = new AccessTeamDoc
            {
                Key = key, CompanyId = company, Name = key, ParentKey = $"everyone-{company}",
                EntraGroups = linkedGroups.Select(g => new EntraGroupLink { GroupId = g, Name = g }).ToList(),
            };
            (Store.Teams.TryGetValue(company, out var l) ? l : Store.Teams[company] = new List<AccessTeamDoc>
            {
                new() { Key = $"everyone-{company}", CompanyId = company, Name = "Everyone", Everyone = true },
            }).Add(t);
            return t;
        }

        public AccessTeamDoc Get(long company, string key) => Store.Teams[company].First(t => t.Key == key);
        public void Connect(long company, string tenant) => Store.States[company] = new EntraDirectoryState { Status = "connected", TenantId = tenant };
    }

    private static World NewWorld() => new()
    {
        Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options),
    };

    // ------------------------------------------------------------------ sign-in

    [Fact]
    public async Task SignIn_adds_managed_membership_through_nested_groups()
    {
        var w = NewWorld();
        w.Connect(CoA, TenantA);
        var ana = w.Person(CoA, "Ana", "ana@a.com", TenantA, Oid(1));
        w.Dir.AddUser(TenantA, Oid(1), "Ana", "ana@a.com");
        // Ops-All ⊃ Ops-EU ⊃ Ana
        w.Dir.AddGroup(TenantA, Gid(2), "Ops-EU", Oid(1));
        w.Dir.AddGroup(TenantA, Gid(1), "Ops-All", Gid(2));
        w.Team(CoA, "ops", Gid(1));

        var check = await w.Sync.OnMicrosoftSignInAsync(ana, TenantA, Oid(1));

        check.Blocked.Should().BeFalse();
        var m = w.Get(CoA, "ops").Members.Should().ContainSingle().Subject;
        m.UserId.Should().Be(ana.Id);
        m.Source.Should().Be("entra");
        m.Groups.Should().Equal(Gid(1));
        w.Audit.Events.Should().Contain(e => e.Action == "team.member.add" && e.Id == "ops");
    }

    [Fact]
    public async Task SignIn_removes_managed_membership_when_person_left_the_group_but_keeps_manual_members()
    {
        var w = NewWorld();
        w.Connect(CoA, TenantA);
        var ana = w.Person(CoA, "Ana", "ana@a.com", TenantA, Oid(1));
        var bob = w.Person(CoA, "Bob", "bob@a.com", TenantA, Oid(2));
        w.Dir.AddUser(TenantA, Oid(1), "Ana", "ana@a.com");
        w.Dir.AddUser(TenantA, Oid(2), "Bob", "bob@a.com");
        w.Dir.AddGroup(TenantA, Gid(1), "Ops");   // nobody in it any more
        var team = w.Team(CoA, "ops", Gid(1));
        team.Members.Add(new AccessTeamMember { UserId = ana.Id, Source = "entra", Groups = new() { Gid(1) } });
        team.Members.Add(new AccessTeamMember { UserId = bob.Id });   // added by hand

        await w.Sync.OnMicrosoftSignInAsync(ana, TenantA, Oid(1));
        await w.Sync.OnMicrosoftSignInAsync(bob, TenantA, Oid(2));

        w.Get(CoA, "ops").Members.Select(m => m.UserId).Should().Equal(bob.Id);
        w.Audit.Events.Should().ContainSingle(e => e.Action == "team.member.remove");
    }

    [Fact]
    public async Task SignIn_with_a_disabled_account_is_refused_and_deactivates_then_reenabling_brings_it_back()
    {
        var w = NewWorld();
        w.Connect(CoA, TenantA);
        var ana = w.Person(CoA, "Ana", "ana@a.com", TenantA, Oid(1));
        w.Dir.AddUser(TenantA, Oid(1), "Ana", "ana@a.com", enabled: false);

        var check = await w.Sync.OnMicrosoftSignInAsync(ana, TenantA, Oid(1));

        check.Blocked.Should().BeTrue();
        (await w.Db.Users.FindAsync(ana.Id))!.Status.Should().Be("disabled");
        w.Store.States[CoA].DeactivatedUserIds.Should().Contain(ana.Id);
        w.Audit.Events.Should().Contain(e => e.Action == "user.deactivate");

        w.Dir.AddUser(TenantA, Oid(1), "Ana", "ana@a.com", enabled: true);
        (await w.Sync.OnMicrosoftSignInAsync(ana, TenantA, Oid(1))).Blocked.Should().BeFalse();
        (await w.Db.Users.FindAsync(ana.Id))!.Status.Should().Be("active");
    }

    [Fact]
    public async Task SignIn_from_another_tenant_or_without_a_connection_changes_nothing()
    {
        var w = NewWorld();
        var ana = w.Person(CoA, "Ana", "ana@a.com", TenantA, Oid(1));
        w.Dir.AddUser(TenantA, Oid(1), "Ana", "ana@a.com", enabled: false);
        w.Team(CoA, "ops", Gid(1));

        (await w.Sync.OnMicrosoftSignInAsync(ana, TenantA, Oid(1))).Blocked.Should().BeFalse("no directory is connected");
        w.Connect(CoA, TenantA);
        (await w.Sync.OnMicrosoftSignInAsync(ana, TenantB, Oid(1))).Blocked.Should().BeFalse("the sign-in came from another tenant");
        w.Dir.TenantsCalled.Should().BeEmpty();
        (await w.Db.Users.FindAsync(ana.Id))!.Status.Should().Be("active");
    }

    // ------------------------------------------------------------------ background sync (delta)

    [Fact]
    public async Task Delta_sync_applies_adds_and_removals_of_changed_groups_including_nested_changes()
    {
        var w = NewWorld();
        w.Connect(CoA, TenantA);
        var ana = w.Person(CoA, "Ana", "ana@a.com", TenantA, Oid(1));
        var bob = w.Person(CoA, "Bob", "bob@a.com", TenantA, Oid(2));
        var cy = w.Person(CoA, "Cy", "cy@a.com", TenantA, Oid(3));
        foreach (var (o, n) in new[] { (1, "Ana"), (2, "Bob"), (3, "Cy") }) w.Dir.AddUser(TenantA, Oid(o), n, $"{n.ToLower()}@a.com");
        w.Dir.AddUser(TenantA, Oid(9), "Newbie", "newbie@a.com");   // no ValuePulse account yet
        w.Dir.AddGroup(TenantA, Gid(2), "Ops-EU", Oid(2));
        w.Dir.AddGroup(TenantA, Gid(1), "Ops-All", Oid(1), Gid(2), Oid(9));
        w.Dir.AddGroup(TenantA, Gid(5), "Finance", Oid(3));
        w.Team(CoA, "ops", Gid(1));
        w.Team(CoA, "fin", Gid(5));

        var first = await w.Sync.SyncCompanyAsync(CoA, "schedule");
        first!.Error.Should().BeNull();
        w.Get(CoA, "ops").Members.Select(m => m.UserId).Should().BeEquivalentTo(new[] { ana.Id, bob.Id });
        w.Get(CoA, "fin").Members.Select(m => m.UserId).Should().Equal(cy.Id);
        first.Counts.NotSignedUp.Should().Be(1);
        w.Get(CoA, "ops").EntraGroups[0].NestedGroupIds.Should().Equal(Gid(2));
        // the nested group found starts a new delta that watches it too; with nothing changed, nothing moves
        (await w.Sync.SyncCompanyAsync(CoA, "schedule"))!.Counts.Added.Should().Be(0);
        w.Store.States[CoA].GroupDeltaLink.Should().NotBeNull();

        // Bob leaves the nested group, Cy joins it; only Ops-EU changed
        w.Dir.Groups[TenantA][Gid(2)] = ("Ops-EU", new List<string> { Oid(3) });
        w.Dir.ChangedGroups.Add(Gid(2));
        var savesBefore = w.Store.TeamSaves;
        var second = await w.Sync.SyncCompanyAsync(CoA, "schedule");

        second!.Counts.Added.Should().Be(1);
        second.Counts.Removed.Should().Be(1);
        w.Get(CoA, "ops").Members.Select(m => m.UserId).Should().BeEquivalentTo(new[] { ana.Id, cy.Id });
        w.Get(CoA, "fin").Members.Select(m => m.UserId).Should().Equal(cy.Id);
        (w.Store.TeamSaves - savesBefore).Should().Be(1, "the finance group didn't change, so its team isn't rewritten");
        w.Store.States[CoA].LastSync!.Added.Should().Be(1);
        w.Store.States[CoA].LastSyncAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Delta_sync_deactivates_people_disabled_or_deleted_in_Entra()
    {
        var w = NewWorld();
        w.Connect(CoA, TenantA);
        var ana = w.Person(CoA, "Ana", "ana@a.com", TenantA, Oid(1));
        var bob = w.Person(CoA, "Bob", "bob@a.com", TenantA, Oid(2));
        w.Dir.AddUser(TenantA, Oid(1), "Ana", "ana@a.com");
        w.Dir.AddUser(TenantA, Oid(2), "Bob", "bob@a.com");
        await w.Sync.SyncCompanyAsync(CoA, "schedule");

        w.Dir.UserChanges.Add(new EntraUserChange(Oid(1), false, false));
        w.Dir.UserChanges.Add(new EntraUserChange(Oid(2), null, true));
        var r = await w.Sync.SyncCompanyAsync(CoA, "schedule");

        r!.Counts.Deactivated.Should().Be(2);
        (await w.Db.Users.FindAsync(ana.Id))!.Status.Should().Be("disabled");
        (await w.Db.Users.FindAsync(bob.Id))!.Status.Should().Be("disabled");

        w.Dir.UserChanges.Add(new EntraUserChange(Oid(1), true, false));
        (await w.Sync.SyncCompanyAsync(CoA, "schedule"))!.Counts.Reactivated.Should().Be(1);
        (await w.Db.Users.FindAsync(ana.Id))!.Status.Should().Be("active");
    }

    [Fact]
    public async Task Removals_that_would_lock_the_company_out_are_held_back()
    {
        var w = NewWorld();
        w.Connect(CoA, TenantA);
        var ana = w.Person(CoA, "Ana", "ana@a.com", TenantA, Oid(1));
        w.Dir.AddUser(TenantA, Oid(1), "Ana", "ana@a.com");
        w.Dir.AddGroup(TenantA, Gid(1), "Admins");
        var team = w.Team(CoA, "admins", Gid(1));
        team.Members.Add(new AccessTeamMember { UserId = ana.Id, Source = "entra", Groups = new() { Gid(1) } });
        w.Lockout.LocksOut = true;

        var r = await w.Sync.SyncCompanyAsync(CoA, "manual");

        r!.Counts.KeptForSafety.Should().Be(1);
        r.Counts.Removed.Should().Be(0);
        w.Get(CoA, "admins").Members.Select(m => m.UserId).Should().Equal(ana.Id);
    }

    // ------------------------------------------------------------------ link preview

    [Fact]
    public async Task Link_preview_reports_what_would_change_without_saving_then_link_applies_it()
    {
        var w = NewWorld();
        w.Connect(CoA, TenantA);
        var ana = w.Person(CoA, "Ana", "ana@a.com", TenantA, Oid(1));
        var bob = w.Person(CoA, "Bob", "BOB@a.com");   // no Microsoft sign-in yet: matched by email
        var cy = w.Person(CoA, "Cy", "cy@a.com");
        w.Dir.AddUser(TenantA, Oid(1), "Ana", "ana@a.com");
        w.Dir.AddUser(TenantA, Oid(2), "Bob", "bob@a.com");
        w.Dir.AddUser(TenantA, Oid(9), "Newbie", "newbie@a.com");
        w.Dir.AddGroup(TenantA, Gid(1), "Sales", Oid(1), Oid(2), Oid(9));
        var team = w.Team(CoA, "sales");
        team.Members.Add(new AccessTeamMember { UserId = ana.Id });   // already a member by hand
        team.Members.Add(new AccessTeamMember { UserId = cy.Id });

        var p = await w.Sync.PreviewAsync(CoA, "sales", Gid(1), unlink: false);

        p.Diff.Added.Should().Equal(bob.Id);
        p.Diff.Removed.Should().BeEmpty();
        p.GroupMembers.Should().Be(3);
        p.NotSignedUp.Should().Be(1);
        w.Store.TeamSaves.Should().Be(0);
        w.Get(CoA, "sales").EntraGroups.Should().BeEmpty();

        var (_, applied) = await w.Sync.LinkAsync(CoA, "sales", Gid(1), "admin@a.com", 42);
        applied.Added.Should().Be(1);
        var after = w.Get(CoA, "sales");
        after.EntraGroups.Should().ContainSingle(g => g.GroupId == Gid(1) && g.Name == "Sales" && g.LinkedBy == "admin@a.com");
        after.Members.Single(m => m.UserId == ana.Id).Source.Should().BeNull("a member added by hand stays manual");
        after.Members.Single(m => m.UserId == bob.Id).Source.Should().Be("entra");
        w.Audit.Events.Should().Contain(e => e.Action == "team.entra.link");

        var unlink = await w.Sync.PreviewAsync(CoA, "sales", Gid(1), unlink: true);
        unlink.Diff.Removed.Should().Equal(bob.Id);
        (await w.Sync.UnlinkAsync(CoA, "sales", Gid(1), 42)).Removed.Should().Be(1);
        w.Get(CoA, "sales").Members.Select(m => m.UserId).Should().BeEquivalentTo(new[] { ana.Id, cy.Id });
    }

    // ------------------------------------------------------------------ company scoping

    [Fact]
    public async Task Everything_stays_within_the_company_and_its_own_tenant()
    {
        var w = NewWorld();
        w.Connect(CoA, TenantA);
        w.Connect(CoB, TenantB);
        // the same email in company B must not be matched or claimed for company A
        var other = w.Person(CoB, "Zed", "zed@a.com");
        w.Dir.AddUser(TenantA, Oid(7), "Zed", "zed@a.com");
        w.Dir.AddGroup(TenantA, Gid(1), "Ops", Oid(7));
        w.Team(CoA, "ops", Gid(1));
        w.Team(CoB, "ops-b");

        (await w.Sync.LocalIdsAsync(CoA, TenantA, new[] { w.Dir.Users[TenantA][Oid(7)] })).Should().BeEmpty();
        var act = () => w.Sync.ResolveUserAsync(CoA, Oid(7), 1);
        (await act.Should().ThrowAsync<EntraDirectoryException>()).WithMessage("*another organization*");

        await w.Sync.SyncCompanyAsync(CoA, "manual");
        w.Get(CoA, "ops").Members.Should().BeEmpty();
        w.Get(CoB, "ops-b").Members.Should().BeEmpty();
        (await w.Db.Users.FindAsync(other.Id))!.Status.Should().Be("active");

        // company B's directory calls only ever name tenant B
        w.Dir.TenantsCalled.Clear();
        await w.Sync.SyncCompanyAsync(CoB, "manual");
        w.Dir.TenantsCalled.Should().OnlyContain(t => t == TenantB);
        var p = () => w.Sync.PreviewAsync(CoB, "ops", Gid(1), unlink: false);
        await p.Should().ThrowAsync<KeyNotFoundException>("company A's team isn't visible to company B");
    }

    [Fact]
    public async Task Picking_an_Entra_person_creates_their_account_just_in_time_linked_to_their_object_id()
    {
        var w = NewWorld();
        w.Connect(CoA, TenantA);
        w.Dir.AddUser(TenantA, Oid(4), "Dee", "dee@a.com");

        var (user, created) = await w.Sync.ResolveUserAsync(CoA, Oid(4), 1);

        created.Should().BeTrue();
        user.CompanyId.Should().Be(CoA);
        user.Status.Should().Be("active");
        (await w.Db.Roles.FindAsync(user.RoleId))!.Name.Should().Be(ExternalAccountLinker.NewMemberRole);
        (await w.Db.UserExternalLogins.SingleAsync()).ProviderKey.Should().Be(EntraDirectorySync.LinkKey(TenantA, Oid(4)));
        var (again, createdAgain) = await w.Sync.ResolveUserAsync(CoA, Oid(4), 1);
        again.Id.Should().Be(user.Id);
        createdAgain.Should().BeFalse();
        w.Audit.Events.Should().ContainSingle(e => e.Action == "user.create");
    }

    [Fact]
    public void Reconcile_never_touches_members_added_by_hand()
    {
        var team = new AccessTeamDoc { Key = "t", CompanyId = CoA, EntraGroups = { new EntraGroupLink { GroupId = Gid(1) } } };
        team.Members.Add(new AccessTeamMember { UserId = 1, Type = "maintainer" });
        team.Members.Add(new AccessTeamMember { UserId = 2, Source = "entra", Groups = new() { Gid(1) } });

        var diff = EntraDirectorySync.Reconcile(team, new Dictionary<long, List<string>> { [1] = new() { Gid(1) }, [3] = new() { Gid(1) } });

        diff.Added.Should().Equal(3L);
        diff.Removed.Should().Equal(2L);
        diff.After.Members.Single(m => m.UserId == 1).Should().Match<AccessTeamMember>(m => m.Source == null && m.Type == "maintainer");
        team.Members.Should().HaveCount(2, "the original is not changed");
    }

    [Fact]
    public void Reconcile_keeps_Entra_and_Google_memberships_apart()
    {
        var team = new AccessTeamDoc
        {
            Key = "t", CompanyId = CoA,
            EntraGroups = { new EntraGroupLink { GroupId = Gid(1) } },
            GoogleGroups = { new EntraGroupLink { GroupId = "03abc123" } },
        };
        team.Members.Add(new AccessTeamMember { UserId = 1, Source = "entra", Groups = new() { Gid(1) } });
        team.Members.Add(new AccessTeamMember { UserId = 2, Source = "google", Groups = new() { "03abc123" } });

        // a Google sync that finds nobody in its group removes only the Google member
        var google = EntraDirectorySync.Reconcile(team, EntraDirectorySync.Desired(team, new Dictionary<string, IReadOnlyCollection<long>> { ["03abc123"] = new long[] { 1 } }, "google"), source: "google");
        google.Removed.Should().Equal(2L);
        google.Added.Should().BeEmpty("person 1 is already in the team through Entra");
        google.After.Members.Single(m => m.UserId == 1).Source.Should().Be("entra");

        // an Entra sync never touches Google members
        var e = EntraDirectorySync.Reconcile(team, new Dictionary<long, List<string>>());
        e.Removed.Should().Equal(1L);
        e.After.Members.Single(m => m.UserId == 2).Source.Should().Be("google");
        team.Members.All(m => m.Managed).Should().BeTrue();
    }
}
