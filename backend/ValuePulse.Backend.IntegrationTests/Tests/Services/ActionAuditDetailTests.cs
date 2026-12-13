using ValuePulse.Backend.API.Services.OntologyActions;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>The audit detail for ontology action steps names columns, never cell values (least data).</summary>
public class ActionAuditDetailTests
{
    private static OntologyActionRunDoc Run() => new()
    {
        Key = "abc123", ActionName = "Ground aircraft", KeyColumn = "tail_no", KeyValue = "N123",
        Changes = new() { ["status"] = "Maintenance-SECRET-NEW", ["note"] = "new-cell-text" },
        Previous = new() { ["status"] = "Active-SECRET-OLD", ["note"] = "old-cell-text" },
    };

    [Fact]
    public void Detail_names_action_row_columns_and_run()
    {
        var d = ActionAuditDetail.Build("pending", Run(), null);
        Assert.Contains("pending", d);
        Assert.Contains("Ground aircraft", d);
        Assert.Contains("tail_no = N123", d);
        Assert.Contains("status, note", d);
        Assert.Contains("abc123", d);
    }

    [Fact]
    public void Detail_holds_no_new_or_previous_cell_values()
    {
        var d = ActionAuditDetail.Build("auto-applied", Run(), null);
        Assert.DoesNotContain("SECRET", d);
        Assert.DoesNotContain("cell-text", d);
    }

    [Fact]
    public void Detail_names_the_automation_when_there_is_one()
    {
        Assert.Contains("automation \"Nightly check\"", ActionAuditDetail.Build("pending", Run(), "Nightly check"));
        Assert.DoesNotContain("automation", ActionAuditDetail.Build("pending", Run(), null));
    }
}
