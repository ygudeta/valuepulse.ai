using System.Reflection;
using ValuePulse.Backend.API.Service;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The object page's action history finds runs keyed on the action's key column when it differs from the identity column
/// (A15 A14: a run on order_code "WO-1007" belongs to the object whose id is 1).
/// </summary>
public class ObjectExplorerHistoryKeyTests
{
    private static List<Dictionary<string, string>> Keys(params (string Column, string? Value)[] k) =>
        (List<Dictionary<string, string>>)typeof(OntologyGraphExplorerService)
            .GetMethod("HistoryKeys", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[] { k.AsEnumerable() })!;

    [Fact]
    public void Action_key_column_value_is_a_history_key()
    {
        var keys = Keys(("Order_Code", "WO-1007"));
        var k = Assert.Single(keys);
        Assert.Equal("order_code", k["c"]); // compared with LOWER(r.keyColumn)
        Assert.Equal("WO-1007", k["v"]);
    }

    [Fact]
    public void Empty_values_and_duplicates_are_left_out()
    {
        var keys = Keys(("order_code", "WO-1007"), ("ORDER_CODE", " WO-1007 "), ("site", null), ("status", ""), ("", "x"));
        Assert.Single(keys);
    }

    [Fact]
    public void Several_key_columns_each_give_a_key()
    {
        var keys = Keys(("order_code", "WO-1007"), ("legacy_ref", "L-9"));
        Assert.Equal(new[] { "order_code", "legacy_ref" }, keys.Select(x => x["c"]));
    }
}
