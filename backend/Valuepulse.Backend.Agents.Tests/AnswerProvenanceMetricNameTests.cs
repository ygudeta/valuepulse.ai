using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Mapper;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>A metric's name must not name a column or table the reader may not see (A16).</summary>
public class AnswerProvenanceMetricNameTests
{
    private static ProvenanceMetricDto Metric(string name, string formula, string kind = "composed") =>
        new() { Name = name, Kind = kind, Formula = formula };

    private static AnswerProvenanceDto Build(string sql, ProvenanceMetricDto metric, string[]? hiddenColumns = null,
        string[]? hiddenTables = null, bool withhold = false) =>
        AnswerProvenanceBuilder.Build(sql, null, new[] { "staff" }, new[] { metric }, 1, 42, hiddenColumns,
            hiddenTables: hiddenTables, withholdQuery: withhold);

    // an aggregate without an alias is named by its own expression; an alias is humanized ("base_salary" -> "Base salary")
    [Theory]
    [InlineData("SUM(salary)", "SUM(salary)", "salary")]
    [InlineData("Total salary", "SUM(salary)", "salary")]
    [InlineData("Base salary", "SUM(x)", "base_salary")]
    public void A_name_that_names_a_protected_column_is_dropped(string name, string formula, string column)
    {
        var p = Build($"SELECT {formula} FROM staff", Metric(name, formula), hiddenColumns: new[] { column });
        Assert.All(p.Metrics, m => Assert.Equal("", m.Name));
    }

    [Theory]
    [InlineData("SUM(payroll.amount)", "composed")]
    [InlineData("Payroll total", "business")]
    [InlineData("Staff pay", "semantic")]
    public void A_name_that_names_an_owner_only_table_is_dropped(string name, string kind)
    {
        var metric = Metric(name, "SUM(amount)", kind);
        metric.Certification = "Certified";
        var p = Build("SELECT SUM(amount) FROM flights", metric, hiddenTables: new[] { "payroll", "staff_pay" });
        Assert.All(p.Metrics, m =>
        {
            Assert.Equal("", m.Name);
            Assert.Null(m.Certification);
        });
    }

    [Fact]
    public void A_name_taken_from_a_withheld_query_is_dropped()
    {
        var p = Build("SELECT SUM(salary) FROM staff", Metric("SUM(salary)", "SUM(salary)"), withhold: true);
        Assert.All(p.Metrics, m => Assert.Equal("", m.Name));
    }

    [Fact]
    public void A_catalogue_name_that_names_nothing_hidden_stays_when_the_query_is_withheld()
    {
        var p = Build("SELECT SUM(x) FROM staff", Metric("Headcount cost", "SUM(x)", "business"), withhold: true);
        Assert.Equal("Headcount cost", p.Metrics[0].Name);
    }

    [Fact]
    public void A_name_over_readable_columns_stays()
    {
        var p = Build("SELECT SUM(cancelled) FROM staff", Metric("Cancelled flights", "SUM(cancelled)"), hiddenColumns: new[] { "salary" });
        Assert.Equal("Cancelled flights", p.Metrics[0].Name);
    }
}
