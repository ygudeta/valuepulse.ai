using FluentAssertions;
using ValuePulse.Backend.API.Hubs;
using static ValuePulse.Backend.API.Hubs.ChatResearchService;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Pure unit tests for Deep research's figure check: a share's denominator agrees with its cited step, and the preferred source is chosen by rule.</summary>
public class DeepResearchFiguresTests
{
    // step 1: heroes per publisher, heroes with a publisher only (747), but the SQL computed the shares over all 750 heroes
    private static ResearchStepTable PublishersOn747() => new()
    {
        Number = 1,
        Columns = new[] { "publisher_name", "superhero_count", "share_of_total_pct" },
        Rows = new IReadOnlyList<object?>[]
        {
            new object?[] { "Marvel Comics", 387L, 51.6 },
            new object?[] { "DC Comics", 224L, 29.9 },
            new object?[] { "Other", 136L, 18.1 },
        },
        Stats = "Computed in the warehouse over the FULL result (3 rows, no row limit): superhero_count: total 747, average 249, min 136, max 387; share_of_total_pct: total 99.6, average 33.2, min 18.1, max 51.6.",
    };

    // step 3: the whole catalog, no filter (750)
    private static ResearchStepTable AllHeroes() => new()
    {
        Number = 3,
        Columns = new[] { "total_heroes", "complete_records" },
        Rows = new IReadOnlyList<object?>[] { new object?[] { 750L, 558L } },
    };

    private static Report Defective() => new()
    {
        KeyFigures = new()
        {
            new KeyFigure { Label = "Total heroes", Value = "750", Note = "all heroes", Step = 3 },
            new KeyFigure { Label = "Marvel share", Value = "51.6%", Note = "387 heroes", Step = 1 },
            new KeyFigure { Label = "DC share", Value = "29.9%", Note = "224 heroes", Step = 1 },
        },
        CrossChecks = new()
        {
            new CrossCheck
            {
                Status = "differ", Steps = new() { 1, 3 },
                Text = "Total heroes differ slightly: 747 in step 1 versus 750 in step 3. Documents quote Marvel at 51.8%. So the step 1 figures are preferred.",
            },
        },
    };

    [Fact]
    public void AShareComputedOn750ButCitingTheStepThatTotals747IsCorrected()
    {
        var report = Defective();
        var (corrected, changes) = DeepResearchFigures.Reconcile(report, new[] { PublishersOn747(), AllHeroes() });

        var marvel = report.KeyFigures.Single(f => f.Label == "Marvel share");
        var dc = report.KeyFigures.Single(f => f.Label == "DC share");
        // 387/750 = 51.6% is a share of the full count: it now cites step 3, whose total is 750, and says so
        marvel.Step.Should().Be(3);
        marvel.Value.Should().Be("51.6%");
        marvel.Note.Should().Contain("387 of 750").And.Contain("from step 1");
        dc.Step.Should().Be(3);
        dc.Value.Should().Be("29.9%");
        corrected.Should().Contain(new[] { marvel, dc });
        changes.Should().NotBeEmpty();

        // every share's denominator equals the total of the step it cites
        foreach (var f in new[] { marvel, dc })
        {
            var total = DeepResearchFigures.Total(f.Step == 1 ? PublishersOn747() : AllHeroes())!.Value;
            var count = double.Parse(f.Note!.Split(' ')[0]);
            Math.Round(count / total * 100, 1).Should().Be(double.Parse(f.Value.TrimEnd('%'), System.Globalization.CultureInfo.InvariantCulture));
        }

        // the disagreement paragraph agrees: the full count (step 3) is preferred, never "step 1 is preferred"
        var text = report.CrossChecks.Single().Text;
        text.Should().NotContain("step 1 figures are preferred");
        text.Should().Contain("Preferred: step 3 (750)");
        text.Should().Contain("747 in step 1"); // a true statement of the totals stays
        text.Should().Contain("Documents quote Marvel at 51.8%");
    }

    [Fact]
    public void AShareOnASmallerFilteredTotalIsRecomputedOnTheCitedFullCount()
    {
        // step 1 now holds the full count (750) and its share column was computed on a filtered 747
        var full = new ResearchStepTable
        {
            Number = 1,
            Columns = new[] { "publisher_name", "superhero_count", "share_pct" },
            Rows = new IReadOnlyList<object?>[]
            {
                new object?[] { "Marvel Comics", 387L, 51.8 },
                new object?[] { "DC Comics", 224L, 30.0 },
                new object?[] { "No publisher", 3L, 0.4 },
                new object?[] { "Other", 136L, 18.2 },
            },
        };
        var linked = new ResearchStepTable { Number = 2, Columns = new[] { "heroes_with_publisher" }, Rows = new IReadOnlyList<object?>[] { new object?[] { 747L } } };
        var report = new Report
        {
            Answer = "Marvel holds 51.8% of heroes.",
            KeyFigures = new() { new KeyFigure { Label = "Marvel share", Value = "51.8%", Note = "387 heroes", Step = 1 } },
        };

        DeepResearchFigures.Reconcile(report, new[] { full, linked });

        var f = report.KeyFigures.Single();
        f.Step.Should().Be(1);
        f.Value.Should().Be("51.6%");
        f.Note.Should().Contain("387 of 750 (step 1 total)");
        report.Answer.Should().Be("Marvel holds 51.6% of heroes."); // the text says what the tile says
        // the pair that disagreed is now listed, with the rule
        report.CrossChecks.Should().ContainSingle(c => c.Status == "differ" && c.Text.Contains("Preferred: step 1 (750)"));
    }

    [Fact]
    public void AConsistentReportIsLeftUntouched()
    {
        var report = new Report
        {
            KeyFigures = new()
            {
                new KeyFigure { Label = "Total heroes", Value = "747", Note = "with a publisher", Step = 1 },
                new KeyFigure { Label = "Marvel share", Value = "51.8%", Note = "387 heroes", Step = 1 },
                new KeyFigure { Label = "DC share", Value = "30.0%", Note = "224 heroes", Step = 1 },
                new KeyFigure { Label = "Growth", Value = "12.5%", Note = "vs last year", Step = 1 },
            },
            CrossChecks = new() { new CrossCheck { Status = "agree", Steps = new() { 1 }, Text = "Documents agree on Marvel's lead." } },
        };
        var before = System.Text.Json.JsonSerializer.Serialize(report);

        var (corrected, changes) = DeepResearchFigures.Reconcile(report, new[] { PublishersOn747(), AllHeroes() });

        System.Text.Json.JsonSerializer.Serialize(report).Should().Be(before);
        corrected.Should().BeEmpty();
        changes.Should().BeEmpty();
    }

    [Fact]
    public void ThePreferredSourceIsTheFullCountWhateverTheOrderOrTheWritersWords()
    {
        DeepResearchFigures.Preferred(new[] { PublishersOn747(), AllHeroes() }).Should().Be(3);
        DeepResearchFigures.Preferred(new[] { AllHeroes(), PublishersOn747() }).Should().Be(3);
        // a tie goes to the lower step number
        var same = new ResearchStepTable { Number = 2, Columns = new[] { "n" }, Rows = new IReadOnlyList<object?>[] { new object?[] { 750L } } };
        DeepResearchFigures.Preferred(new[] { AllHeroes(), same }).Should().Be(2);

        // two runs whose writers prefer opposite steps end with the same statement
        static string Run(string writer)
        {
            var r = new Report { CrossChecks = new() { new CrossCheck { Status = "differ", Steps = new() { 3, 1 }, Text = writer } } };
            DeepResearchFigures.Reconcile(r, new[] { PublishersOn747(), AllHeroes() });
            return r.CrossChecks.Single().Text;
        }
        var a = Run("The totals differ by 3 heroes. The 747 in step 1 is preferred.");
        var b = Run("The totals differ by 3 heroes. Step 3 is the full count and should be used.");
        a.Should().Be(b);
        a.Should().Be("The totals differ by 3 heroes. Step 1 totals 747 and step 3 totals 750. Preferred: step 3 (750), the full count (the larger total, nothing filtered out). Each key-figure share is of the total of the step it cites.");
    }

    [Fact]
    public void ACountWronglyAttributedToAStepIsDroppedFromTheDisagreement()
    {
        // both steps really total 750: "747 in step 1" is not in step 1's result
        var step1 = new ResearchStepTable
        {
            Number = 1,
            Columns = new[] { "publisher_name", "superhero_count" },
            Rows = new IReadOnlyList<object?>[] { new object?[] { "Marvel Comics", 387L }, new object?[] { "DC Comics", 224L }, new object?[] { "Other", 139L } },
        };
        var r = new Report { CrossChecks = new() { new CrossCheck { Status = "differ", Steps = new() { 1, 3 }, Text = "Totals differ: 747 in step 1 versus 750 in step 3. Documents quote 51.8%." } } };
        DeepResearchFigures.Reconcile(r, new[] { step1, AllHeroes() });
        r.CrossChecks.Single().Text.Should().Be("Documents quote 51.8%. Steps 1 and 3 both total 750.");
    }

    [Fact]
    public void TheWarehouseTotalWinsOverTheListedRows()
    {
        var t = new ResearchStepTable
        {
            Number = 1,
            Columns = new[] { "publisher_id", "superhero_count" },
            Rows = new IReadOnlyList<object?>[] { new object?[] { 13L, 387L }, new object?[] { 4L, 224L } },
            Stats = "Computed in the warehouse over the FULL result (26 rows, no row limit): superhero_count: total 750, average 28.85",
        };
        DeepResearchFigures.MainColumn(t).Should().Be(1);
        DeepResearchFigures.Total(t).Should().Be(750);
    }

    [Fact]
    public void AShareOnAHiddenTotalIsRecomputedOnTheCitedStepsTotal()
    {
        // the recorded run: the step's rows add up to 747 heroes with a publisher, its share column was computed over all 750,
        // the writer's note says "387 of 747" and the tile said 51.6% (387/750); no step shows the 750
        var step1 = new ResearchStepTable
        {
            Number = 1,
            Columns = new[] { "publisher_name", "superhero_count", "share_of_superheroes" },
            Rows = new IReadOnlyList<object?>[]
            {
                new object?[] { "Marvel Comics", 387L, 0.516 },
                new object?[] { "DC Comics", 224L, 0.2987 },
                new object?[] { "Other", 136L, 0.1813 },
            },
            Stats = "Computed in the warehouse over the FULL result (25 rows, no row limit): superhero_count: total 747, average 29.88; share_of_superheroes: total 1, max 0.52.",
        };
        var step2 = new ResearchStepTable
        {
            Number = 2,
            Columns = new[] { "alignment", "superhero_count", "share_pct" },
            Rows = new IReadOnlyList<object?>[] { new object?[] { "Good", 504L, 67.74 }, new object?[] { "Bad", 212L, 28.49 }, new object?[] { "Neutral", 28L, 3.76 } },
        };
        var report = new Report
        {
            Answer = "Marvel (387 of 747 heroes, 51.6%) and DC (224, 29.9%) hold most heroes.",
            KeyFigures = new()
            {
                new KeyFigure { Label = "Marvel share", Value = "51.6%", Note = "387 of 747", Step = 1 },
                new KeyFigure { Label = "DC share", Value = "29.9%", Note = "224 of 747", Step = 1 },
                new KeyFigure { Label = "Good alignment", Value = "67.7%", Note = "504 of 744", Step = 2 },
            },
            CrossChecks = new() { new CrossCheck { Status = "differ", Steps = new() { 1 }, Text = "Documents cite Marvel at 51.8%. The warehouse count (Marvel 51.6%) is used here." } },
        };

        var (corrected, _) = DeepResearchFigures.Reconcile(report, new[] { step1, step2 });

        report.KeyFigures.Select(f => (f.Value, f.Step, f.Note)).Should().Equal(
            ("51.8%", 1, "387 of 747"), ("30.0%", 1, "224 of 747"), ("67.7%", 2, "504 of 744"));
        corrected.Should().HaveCount(2);
        report.Answer.Should().Be("Marvel (387 of 747 heroes, 51.8%) and DC (224, 30.0%) hold most heroes.");
        report.CrossChecks.Single().Text.Should().EndWith("Key-figure check: Marvel share is 51.8% (387 of 747, step 1), not 51.6%.");
    }

    [Fact]
    public void ARateThatIsNotAShareOfTheTotalIsNotTouched()
    {
        var growth = new ResearchStepTable
        {
            Number = 1,
            Columns = new[] { "region", "orders", "growth_pct" },
            Rows = new IReadOnlyList<object?>[] { new object?[] { "North", 400L, 12.5 }, new object?[] { "South", 600L, -3.0 } },
        };
        var report = new Report { KeyFigures = new() { new KeyFigure { Label = "North growth", Value = "12.5%", Note = "400 orders", Step = 1 } } };
        var (corrected, changes) = DeepResearchFigures.Reconcile(report, new[] { growth });
        report.KeyFigures.Single().Value.Should().Be("12.5%");
        corrected.Should().BeEmpty();
        changes.Should().BeEmpty();
    }
}
