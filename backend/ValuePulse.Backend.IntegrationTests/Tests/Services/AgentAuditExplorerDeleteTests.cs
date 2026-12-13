using FluentAssertions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// An agent's DELETE /explorer with the audit log given to the controller, as in the running app: the per-query rows
/// keep the query names and mark what was not deleted, and no explorer.delete event replaces them.
/// </summary>
public partial class AgentAuditTests
{
    [Fact]
    public async Task Saved_query_delete_by_an_agent_keeps_named_and_failed_rows_when_the_audit_log_is_wired()
    {
        using var r = new Resources();
        ExplorerDb Saved(string name, long owner) => new()
        {
            Name = name, Input = "select 1", SourceFrom = "connection", SourceEntity = "999", CompanyId = Company, OwnerId = owner,
        };
        var mine = Saved("factory-test mine", Agent);
        var theirs = Saved("factory-test theirs", Person);
        // shared with someone else only, so the agent is refused
        var share = new ResourceGrantDb { Id = Guid.NewGuid(), CompanyId = Company, ResourceKind = ResourceGrantKinds.Explorer, Name = "factory-test share", Status = "active", OwnerUserId = Person };
        await r.SaveAsync(mine, theirs);
        share.ResourceId = theirs.Id.ToString();
        share.Permissions.Add(new ResourceGrantPermissionDb { GrantId = share.Id, PermissionKey = "querySave" });
        share.Principals.Add(new ResourceGrantPrincipalDb { GrantId = share.Id, PrincipalKind = "user", PrincipalId = Integration });
        await r.SaveAsync(share);
        const string missing = "987654";

        var done = await r.ActAsync("Explorer", "Delete", "DELETE", null, (sp, ctx) =>
        {
            var db = Given<AppDbContext>(sp);
            var controller = For(new ExplorerController(null!, db, null!, null!, null!, Given<ICurrentUserContext>(sp), null!, null!,
                Given<IResourceAccessEvaluator>(sp), null!, Given<AccessEventLog>(sp)), ctx);
            return controller.Delete(new ExplorerDeleteModel { Queries = new() { mine.Id.ToString(), theirs.Id.ToString(), missing } });
        });

        done.Rows.Should().NotContain(e => S(e, "action") == "explorer.delete", "that event would replace the named rows");
        done.Rows.Where(e => S(e, "action") == "explorer.Delete")
            .Select(e => (S(e, "resourceId"), S(e, "resourceName"), S(e, "result")))
            .Should().BeEquivalentTo(new[]
            {
                (mine.Id.ToString(), (string?)"factory-test mine", (string?)"success"),
                (theirs.Id.ToString(), (string?)"factory-test theirs", (string?)"failed"),
                (missing, (string?)"", (string?)"failed"), // no such query, so no name
            });
    }
}
