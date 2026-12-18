using System.Reflection;
using FluentAssertions;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>A decision that died after claiming (or after applying, before saving 'approved') can be finished later.</summary>
public class McpApprovalRecoveryTests
{
    private class FakeUser : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? m, object?[]? args) => m!.Name switch
        {
            "get_UserId" => 7L, "get_CompanyId" => 3L, _ => throw new NotSupportedException(m.Name),
        };
    }

    private sealed class Store : McpApprovalService
    {
        public Store(McpPendingDoc d) : base(null!, null!, null!, null!, DispatchProxy.Create<ICurrentUserContext, FakeUser>()) { Stored = d; }
        public McpPendingDoc Stored { get; private set; }
        public List<string> Audit { get; } = new();
        public int Applied { get; private set; }
        public bool? RecoveringSeen { get; private set; }
        public bool FailFinalSave { get; set; }

        protected override Task<McpPendingDoc?> LoadAsync(string key) => Task.FromResult<McpPendingDoc?>(Copy(Stored));

        protected override Task SaveAsync(McpPendingDoc d)
        {
            if (d.ExpectedStatus != null && Stored.Status != d.ExpectedStatus) throw new McpApprovalException(409, "decided meanwhile");
            if (FailFinalSave && d.Status == "approved") throw new InvalidOperationException("storage down");
            Stored = Copy(d);
            return Task.CompletedTask;
        }

        // the change is applied once; a repeat on recovery is allowed
        protected override Task ApplyAsync(McpPendingDoc d, CancellationToken ct)
        {
            RecoveringSeen = d.Recovering;
            Applied++;
            return Task.CompletedTask;
        }

        // the item shows the change once it has been applied
        protected override Task<bool> IsAppliedAsync(McpPendingDoc d, CancellationToken ct) => Task.FromResult(Applied > 0);

        protected override Task AuditDecisionAsync(McpPendingDoc d, string action, string detail, CancellationToken ct)
        {
            Audit.Add(action);
            return Task.CompletedTask;
        }

        private static McpPendingDoc Copy(McpPendingDoc d) => new()
        {
            Key = d.Key, CompanyId = d.CompanyId, OwnerId = d.OwnerId, Kind = d.Kind, ResourceId = d.ResourceId, ResourceName = d.ResourceName,
            Change = new(d.Change), Status = d.Status, ExpiresAt = d.ExpiresAt, Snapshot = d.Snapshot, DecidedAt = d.DecidedAt,
        };
    }

    private static McpPendingDoc Doc(string status, DateTime? decidedAt) => new()
    {
        Key = "rec1", CompanyId = 3, OwnerId = 7, Kind = "dashboard_share", ResourceId = "board1", ResourceName = "factory-test",
        Change = new() { ["level"] = "view" }, ExpiresAt = DateTime.UtcNow.AddDays(1), Snapshot = "same", Status = status, DecidedAt = decidedAt,
    };

    [Fact]
    public async Task A_stale_deciding_claim_is_taken_over_and_approved_with_an_audit_row()
    {
        var s = new Store(Doc("deciding", DateTime.UtcNow - McpApprovalService.ClaimTimeout - TimeSpan.FromSeconds(5)));
        var r = await s.DecideAsync("rec1", true, false, null, CancellationToken.None);
        r.Status.Should().Be("approved");
        s.Stored.Status.Should().Be("approved");
        s.RecoveringSeen.Should().BeTrue();
        s.Audit.Should().Equal("approved");
    }

    [Fact]
    public async Task A_stale_deciding_claim_can_be_rejected()
    {
        var s = new Store(Doc("deciding", DateTime.UtcNow - TimeSpan.FromMinutes(10)));
        (await s.DecideAsync("rec1", false, false, "no", CancellationToken.None)).Status.Should().Be("rejected");
        s.Applied.Should().Be(0);
        s.Audit.Should().Equal("rejected");
    }

    [Fact]
    public async Task A_fresh_deciding_claim_is_still_refused_because_someone_is_deciding()
    {
        var s = new Store(Doc("deciding", DateTime.UtcNow));
        var act = () => s.DecideAsync("rec1", true, false, null, CancellationToken.None);
        (await act.Should().ThrowAsync<McpApprovalException>()).Which.Status.Should().Be(409);
        s.Applied.Should().Be(0);
    }

    [Fact]
    public async Task A_normal_pending_decision_is_not_marked_as_recovering()
    {
        var s = new Store(Doc("pending", null));
        await s.DecideAsync("rec1", true, false, null, CancellationToken.None);
        s.RecoveringSeen.Should().BeFalse();
    }

    [Fact]
    public async Task When_the_final_save_fails_after_applying_the_request_stays_recoverable_and_a_retry_finishes_it()
    {
        var s = new Store(Doc("pending", null)) { FailFinalSave = true };
        var act = () => s.DecideAsync("rec1", true, false, null, CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>();
        s.Applied.Should().Be(1);
        s.Stored.Status.Should().Be("deciding");
        s.Stored.DecidedAt.Should().NotBeNull();

        // time passes beyond the claim timeout, storage is back
        s.Stored.DecidedAt = DateTime.UtcNow - McpApprovalService.ClaimTimeout - TimeSpan.FromSeconds(1);
        s.FailFinalSave = false;
        (await s.DecideAsync("rec1", true, false, null, CancellationToken.None)).Status.Should().Be("approved");
        s.Stored.Status.Should().Be("approved");
        s.Audit.Should().Equal("approved");
    }
}
