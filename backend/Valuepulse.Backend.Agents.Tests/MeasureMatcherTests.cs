using ValuePulse.Backend.Models.Graph.Semantic;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests;

/// <summary>PulseIQ SQL keeps business metrics and only the generated measures a question mentions.</summary>
public class MeasureMatcherTests
{
    private static Measure M(string name, params string[] syn) => new() { Name = name, Synonyms = syn.ToList(), IsValid = true };

    [Fact]
    public void Keeps_matched_and_business_measures()
    {
        var all = new List<Measure>
        {
            M("problem_loan_rate", "default rate", "delinquency rate"),
            M("total_amount", "principal sum"),
            new() { Name = "board_kpi", BusinessSource = "saved KPI", IsValid = true },
        };
        var picked = MeasureMatcher.Select(all, MeasureMatcher.Terms("What is the default rate by region?")).Select(m => m.Name).ToList();
        Assert.Contains("problem_loan_rate", picked);
        Assert.Contains("board_kpi", picked);
        Assert.DoesNotContain("total_amount", picked);
    }

    [Fact]
    public void Without_a_question_everything_is_kept() =>
        Assert.Equal(2, MeasureMatcher.Select(new[] { M("a"), M("b") }, null).Count());

    [Fact]
    public void Caps_generated_measures() =>
        Assert.Equal(MeasureMatcher.MaxGenerated,
            MeasureMatcher.Select(Enumerable.Range(0, 20).Select(i => M($"loan_metric_{i}")), MeasureMatcher.Terms("loan")).Count());
}
