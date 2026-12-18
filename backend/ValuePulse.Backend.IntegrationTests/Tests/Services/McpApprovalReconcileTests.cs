using System.Reflection;
using FluentAssertions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A decision that crashed part way is settled against the item itself: when the share exists the request is approved
/// (never rejected); when it doesn't, nothing was applied and the decision made now is carried out.
/// </summary>
public class McpApprovalReconcileTests
{
    private class FakeUser : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? m, object?[]? args) => m!.Name switch
        {
            "get_UserId" => 7L, "get_CompanyId" => 3L, _ => throw new NotSupportedException(m.Name),
        };
    }

    /// <summary>Storage with the same guards as the real one (status and claim id), and one shareable item.</summary>
    private sealed class World : McpApprovalService
    {
        public World(McpPendingDoc d) : base(null!, null!, null!, null!, DispatchProxy.Create<ICurrentUserContext, FakeUser>()) { Stored = Copy(d); }
        public McpPendingDoc Stored { get; private set; }
        public List<string> Audit { get; } = new();
        /// <summary>Whether the item is shared as recorded right now.</summary>
        public bool Shared { get; set; }
        public int Applies { get; private set; }
        public bool CrashBeforeApply { get; set; }
        public bool CrashAfterApply { get; set; }
        public bool CheckUnavailable { get; set; }
        /// <summary>What storage held while the change was being applied.</summary>
        public McpPendingDoc? SeenWhileApplying { get; private set; }
        /// <summary>Another process takes the claim over right after this one read the record.</summary>
        public string? ClaimTakenElsewhere { get; set; }

        protected override Task<McpPendingDoc?> LoadAsync(string key)
        {
            var d = Copy(Stored);
            if (ClaimTakenElsewhere != null) { Stored.Claim = ClaimTakenElsewhere; Stored.DecidedAt = DateTime.UtcNow; }
            return Task.FromResult<McpPendingDoc?>(d);
        }

        protected override Task SaveAsync(McpPendingDoc d)
        {
            if (d.ExpectedStatus != null && (Stored.Status != d.ExpectedStatus || (d.ExpectedClaim != null && Stored.Claim != d.ExpectedClaim)))
                throw new McpApprovalException(409, "decided meanwhile");
            Stored = Copy(d);
            return Task.CompletedTask;
        }

        protected override Task<bool> IsAppliedAsync(McpPendingDoc d, CancellationToken ct) =>
            CheckUnavailable ? throw new InvalidOperationException("item store down") : Task.FromResult(Shared);

        // the real contract: a no-op when the change is in place; a crash may come before or after the write
        protected override Task ApplyAsync(McpPendingDoc d, CancellationToken ct)
        {
            SeenWhileApplying = Copy(Stored);
            if (Shared) return Task.CompletedTask;
            if (CrashBeforeApply) throw new InvalidOperationException("crashed before applying");
            Shared = true; Applies++;
            if (CrashAfterApply) throw new InvalidOperationException("crashed after applying");
            return Task.CompletedTask;
        }

        protected override Task AuditDecisionAsync(McpPendingDoc d, string action, string detail, CancellationToken ct)
        {
            Audit.Add(action);
            return Task.CompletedTask;
        }

        public void Age() => Stored.DecidedAt = DateTime.UtcNow - ClaimTimeout - TimeSpan.FromSeconds(5);

        private static McpPendingDoc Copy(McpPendingDoc d) => new()
        {
            Key = d.Key, CompanyId = d.CompanyId, OwnerId = d.OwnerId, Kind = d.Kind, ResourceId = d.ResourceId, ResourceName = d.ResourceName,
            Change = new(d.Change), Status = d.Status, ExpiresAt = d.ExpiresAt, Snapshot = d.Snapshot, DecidedAt = d.DecidedAt, Note = d.Note,
            Decision = d.Decision, DecidedBy = d.DecidedBy, Claim = d.Claim,
        };
    }

    private static McpPendingDoc Doc(string status = "pending", string? decision = null, DateTime? decidedAt = null) => new()
    {
        Key = "rc1", CompanyId = 3, OwnerId = 7, Kind = "dashboard_share", ResourceId = "board1", ResourceName = "factory-test",
        Change = new() { ["level"] = "view" }, ExpiresAt = DateTime.UtcNow.AddDays(1), Snapshot = "same",
        Status = status, Decision = decision, DecidedAt = decidedAt, Claim = status == "deciding" ? "old-claim" : null, DecidedBy = decision == null ? null : 7,
    };

    private static Task<McpPendingDoc> Approve(World w) => w.DecideAsync("rc1", true, false, null, CancellationToken.None);
    private static Task<McpPendingDoc> Reject(World w) => w.DecideAsync("rc1", false, false, "no", CancellationToken.None);

    [Fact]
    public async Task The_claim_records_the_decision_who_and_when_before_anything_is_applied()
    {
        var w = new World(Doc());
        await Approve(w);
        w.SeenWhileApplying!.Status.Should().Be("deciding");
        w.SeenWhileApplying.Decision.Should().Be("approve");
        w.SeenWhileApplying.DecidedBy.Should().Be(7);
        w.SeenWhileApplying.DecidedAt.Should().NotBeNull();
        w.SeenWhileApplying.Claim.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_crash_after_applying_is_finished_as_approved_not_reset_to_pending()
    {
        var w = new World(Doc()) { CrashAfterApply = true };
        (await Approve(w)).Status.Should().Be("approved");
        w.Shared.Should().BeTrue();
        w.Stored.Status.Should().Be("approved");
        w.Audit.Should().Equal("approved");
        w.Applies.Should().Be(1);

        // a later attempt finds it decided
        (await FluentActions.Awaiting(() => Reject(w)).Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(409);
        w.Stored.Status.Should().Be("approved");
    }

    [Fact]
    public async Task A_crash_after_applying_that_cannot_be_checked_keeps_the_claim_and_a_retry_finishes_approved_without_applying_again()
    {
        var w = new World(Doc()) { CrashAfterApply = true, CheckUnavailable = true };
        await FluentActions.Awaiting(() => Approve(w)).Should().ThrowAsync<InvalidOperationException>();
        w.Stored.Status.Should().Be("deciding");
        w.Stored.Decision.Should().Be("approve");
        w.Audit.Should().BeEmpty();

        w.CrashAfterApply = false; w.CheckUnavailable = false; w.Age();
        (await Approve(w)).Status.Should().Be("approved");
        w.Applies.Should().Be(1);
        w.Audit.Should().Equal("approved");
    }

    [Fact]
    public async Task A_crash_before_applying_returns_to_pending_and_can_then_be_rejected_with_nothing_shared()
    {
        var w = new World(Doc()) { CrashBeforeApply = true };
        await FluentActions.Awaiting(() => Approve(w)).Should().ThrowAsync<InvalidOperationException>();
        w.Shared.Should().BeFalse();
        w.Stored.Status.Should().Be("pending");
        w.Stored.Decision.Should().BeNull();

        (await Reject(w)).Status.Should().Be("rejected");
        w.Shared.Should().BeFalse();
        w.Audit.Should().Equal("rejected");
    }

    [Fact]
    public async Task A_stale_approving_claim_whose_share_exists_is_never_rejected()
    {
        var w = new World(Doc("deciding", "approve", DateTime.UtcNow.AddMinutes(-10))) { Shared = true };
        var e = (await FluentActions.Awaiting(() => Reject(w)).Should().ThrowAsync<McpApprovalException>()).Which;
        e.Status.Should().Be(409);
        e.Message.Should().Contain("approved");
        w.Stored.Status.Should().Be("approved");
        w.Stored.Decision.Should().Be("approve");
        w.Audit.Should().Equal("approved");
        w.Shared.Should().BeTrue();
        w.Applies.Should().Be(0);
    }

    [Fact]
    public async Task A_stale_approving_claim_whose_share_is_absent_can_be_rejected_and_shares_nothing()
    {
        var w = new World(Doc("deciding", "approve", DateTime.UtcNow.AddMinutes(-10)));
        (await Reject(w)).Status.Should().Be("rejected");
        w.Shared.Should().BeFalse();
        w.Applies.Should().Be(0);
        w.Audit.Should().Equal("rejected");
    }

    [Fact]
    public async Task A_stale_claim_whose_state_cannot_be_checked_records_nothing()
    {
        var w = new World(Doc("deciding", "approve", DateTime.UtcNow.AddMinutes(-10))) { Shared = true, CheckUnavailable = true };
        (await FluentActions.Awaiting(() => Reject(w)).Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(503);
        w.Stored.Status.Should().Be("deciding");
        w.Audit.Should().BeEmpty();
    }

    [Fact]
    public async Task A_stale_claim_taken_over_elsewhere_meanwhile_is_not_taken_twice()
    {
        var w = new World(Doc("deciding", "approve", DateTime.UtcNow.AddMinutes(-10))) { ClaimTakenElsewhere = "other-process" };
        (await FluentActions.Awaiting(() => Approve(w)).Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(409);
        w.Applies.Should().Be(0);
        w.Stored.Claim.Should().Be("other-process");
        w.Audit.Should().BeEmpty();
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("deciding")]
    public async Task Reject_never_leaves_a_share(string status)
    {
        var w = new World(Doc(status, status == "deciding" ? "reject" : null, status == "deciding" ? DateTime.UtcNow.AddMinutes(-10) : null));
        (await Reject(w)).Status.Should().Be("rejected");
        w.Shared.Should().BeFalse();
        w.Applies.Should().Be(0);
        w.SeenWhileApplying.Should().BeNull();
    }

    /// <summary>The real ApplyAsync with no services: it must return before touching them when the change is in place.</summary>
    private sealed class AlreadyApplied : McpApprovalService
    {
        public AlreadyApplied(McpPendingDoc d) : base(null!, null!, null!, null!, DispatchProxy.Create<ICurrentUserContext, FakeUser>()) { Stored = d; }
        public McpPendingDoc Stored { get; private set; }
        protected override Task<McpPendingDoc?> LoadAsync(string key) => Task.FromResult<McpPendingDoc?>(Stored);
        protected override Task SaveAsync(McpPendingDoc d) => Task.CompletedTask;
        protected override Task<bool> IsAppliedAsync(McpPendingDoc d, CancellationToken ct) => Task.FromResult(true);
        protected override Task AuditDecisionAsync(McpPendingDoc d, string action, string detail, CancellationToken ct) => Task.CompletedTask;
    }

    [Theory]
    [InlineData("dashboard_share")]
    [InlineData("document_share")]
    public async Task Applying_is_idempotent_when_the_exact_change_is_already_in_place(string kind)
    {
        var d = Doc(); d.Kind = kind;
        var s = new AlreadyApplied(d);
        (await s.DecideAsync("rc1", true, false, null, CancellationToken.None)).Status.Should().Be("approved");
    }
}
