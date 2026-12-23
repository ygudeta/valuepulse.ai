using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.EntraId;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A directory deactivation is noted in the governance settings first (only noted accounts are switched back on when the
/// directory enables them again). With the settings unreadable the deactivation is skipped as a whole, so it is retried
/// on the next sign-in or sync instead of leaving a disabled account nobody will switch back on.
/// </summary>
public class DirectoryDeactivationUnreadableTests
{
    private const string Tenant = "11111111-1111-1111-1111-111111111111";
    private const string Oid = "00000000-0000-0000-0000-000000000001";
    private const long Co = 1;

    private sealed class Directory : IEntraDirectory
    {
        public bool? Enabled = false;
        public bool Configured => true;
        public string? ClientId => "client";
        public Task<bool?> IsAccountEnabledAsync(string tenantId, string userId, CancellationToken ct = default) => Task.FromResult(Enabled);
        public Task<IReadOnlyList<string>> TransitiveGroupsOfUserAsync(string tenantId, string userId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>(new List<string>());
        public Task<IReadOnlyList<EntraUser>> SearchUsersAsync(string tenantId, string query, int top = 10, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<EntraGroup>> SearchGroupsAsync(string tenantId, string query, int top = 10, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<EntraUser?> GetUserAsync(string tenantId, string userId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<EntraGroup?> GetGroupAsync(string tenantId, string groupId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<EntraGroupMembers> TransitiveMembersAsync(string tenantId, string groupId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<EntraGroupDelta> GroupDeltaAsync(string tenantId, IReadOnlyCollection<string> groupIds, string? deltaLink, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<EntraUserDelta> UserDeltaAsync(string tenantId, string? deltaLink, CancellationToken ct = default) => throw new NotImplementedException();
        public Task VerifyAsync(string tenantId, CancellationToken ct = default) => Task.CompletedTask;
    }

    /// <summary>Reads work (the sign-in check saw a connected directory); saves refuse while <see cref="Down"/>, as the settings service does when the document can't be read.</summary>
    private sealed class Store : IDirectoryStateStore
    {
        public bool Down;
        public readonly EntraDirectoryState State = new() { Status = "connected", TenantId = Tenant };
        public Task<EntraDirectoryState?> GetAsync(long companyId) => Task.FromResult<EntraDirectoryState?>(State);
        public Task SaveAsync(long companyId, Action<EntraDirectoryState> change, string? by = null)
        {
            if (Down) throw new GovernanceSettingsUnavailableException(companyId);
            change(State);
            return Task.CompletedTask;
        }
        public Task<List<long>> ConnectedCompaniesAsync() => Task.FromResult(new List<long> { Co });
        public Task<List<AccessTeamDoc>> TeamsAsync(long companyId) => Task.FromResult(new List<AccessTeamDoc>());
        public Task SaveTeamAsync(AccessTeamDoc team) => Task.CompletedTask;
    }

    private sealed class Lockout : IDirectoryLockoutCheck
    {
        public Task<bool> LocksOutAsync(long companyId, List<AccessTeamDoc> teamsAfter) => Task.FromResult(false);
    }

    private sealed class Audit : IDirectoryAudit
    {
        public readonly List<string> Actions = new();
        public Task WriteAsync(long companyId, string kind, string resourceId, string action, string? detail, long? actorUserId = null, string via = EntraGroupLink.Source)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Deactivation_is_skipped_while_the_settings_are_unreadable_and_applied_and_noted_on_the_next_try()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var ana = new UserDB { CompanyId = Co, Name = "Ana", Email = "ana@a.com", Status = "active", RoleId = 1, Kind = "person" };
        db.Users.Add(ana);
        db.SaveChanges();
        var dir = new Directory();
        var store = new Store { Down = true };
        var audit = new Audit();
        var sync = new EntraDirectorySync(db, dir, store, new Lockout(), audit, NullLogger<EntraDirectorySync>.Instance);

        // settings unreadable: sign-in is still refused, but nothing is half-applied
        (await sync.OnMicrosoftSignInAsync(ana, Tenant, Oid)).Blocked.Should().BeTrue();
        (await db.Users.FindAsync(ana.Id))!.Status.Should().Be("active", "the deactivation could not be noted, so it is retried rather than applied unnoted");
        store.State.DeactivatedUserIds.Should().BeEmpty();
        audit.Actions.Should().NotContain("user.deactivate");

        // settings readable again: the next sign-in applies and notes it
        store.Down = false;
        (await sync.OnMicrosoftSignInAsync(ana, Tenant, Oid)).Blocked.Should().BeTrue();
        (await db.Users.FindAsync(ana.Id))!.Status.Should().Be("disabled");
        store.State.DeactivatedUserIds.Should().Contain(ana.Id);
        audit.Actions.Should().Contain("user.deactivate");

        // and because it was noted, enabling the account in the directory switches it back on
        dir.Enabled = true;
        (await sync.OnMicrosoftSignInAsync(ana, Tenant, Oid)).Blocked.Should().BeFalse();
        (await db.Users.FindAsync(ana.Id))!.Status.Should().Be("active");
    }
}
