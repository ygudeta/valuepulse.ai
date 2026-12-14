using System.Text.Json;
using FluentAssertions;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Mapper;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Answer quality insights (owners of a data product): grouping, trends, no-data / low-confidence, thumbs-down,
/// glossary gaps, and who may be linked to which thread. The builder is pure, so these run without a database.
/// </summary>
public class AnswerInsightsTests
{
    private static readonly DateTime Now = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    private static InsightRow Row(string thread, string question, double daysAgo, bool canOpen = true, string? quality = "ok", string? reason = null) =>
        new() { Thread = thread, Question = question, At = Now.AddDays(-daysAgo), CanOpen = canOpen, AnswerId = "a-" + thread, Quality = quality, Reason = reason };

    private static AnswerInsights Build(IReadOnlyList<InsightRow> rows, IReadOnlyList<AnswerFeedbackDoc>? feedback = null,
        IEnumerable<string>? openable = null, string? glossary = "", int days = 30) =>
        AnswerInsightsBuilder.Build(rows, feedback ?? new List<AnswerFeedbackDoc>(), (openable ?? Array.Empty<string>()).ToHashSet(), glossary, "Superhero", days, Now);

    // ---------------------------------------------------------------- A2 top questions and trend

    [Fact]
    public void Near_identical_questions_count_as_one_and_match_the_fixture()
    {
        var r = Build(new[]
        {
            Row("t1", "Which hero has the highest strength?", 1),
            Row("t2", "which hero has the HIGHEST strength", 2),
            Row("t3", "Highest strength: which heroes?", 3),
            Row("t4", "How many villains are there?", 4),
        });
        r.Totals.Questions.Should().Be(4);
        r.TopQuestions.Should().HaveCount(2);
        r.TopQuestions[0].Count.Should().Be(3);
        r.TopQuestions[1].Count.Should().Be(1);
    }

    [Fact]
    public void The_trend_compares_with_the_previous_period()
    {
        var r = Build(new[]
        {
            Row("a1", "Who is the strongest hero?", 1), Row("a2", "Who is the strongest hero?", 2), Row("a3", "Who is the strongest hero?", 40),
            Row("b1", "Which publisher has most heroes?", 1), Row("b3", "Which publisher has most heroes?", 35), Row("b4", "Which publisher has most heroes?", 36),
            Row("c1", "List villains by alignment", 3), Row("c2", "List villains by alignment", 38),
            Row("d1", "Average hero height", 1),
        });
        TopQuestion Of(string text) => r.TopQuestions.Single(t => t.Question.Contains(text));
        Of("strongest").Trend.Should().Be("up");
        Of("publisher").Trend.Should().Be("down");
        Of("villains").Trend.Should().Be("steady");
        Of("height").Trend.Should().Be("new");
        Of("strongest").Previous.Should().Be(1);
    }

    [Fact]
    public void The_period_selector_changes_the_results_and_an_empty_product_is_not_an_error()
    {
        var rows = new[] { Row("t1", "Strongest hero?", 3), Row("t2", "Fastest hero?", 20), Row("t3", "Tallest hero?", 80) };
        Build(rows, days: 7).Totals.Questions.Should().Be(1);
        Build(rows, days: 30).Totals.Questions.Should().Be(2);
        Build(rows, days: 90).Totals.Questions.Should().Be(3);

        var empty = Build(Array.Empty<InsightRow>());
        empty.TopQuestions.Should().BeEmpty();
        empty.NeedsAttention.Should().BeEmpty();
        empty.Feedback.Should().BeEmpty();
        empty.GlossaryGaps.Should().BeEmpty();
        empty.Totals.Should().Be(new InsightTotals(0, 0, 0, 0));
        empty.Trend.Should().NotBeEmpty();
    }

    [Fact]
    public void Days_are_clamped_to_7_30_or_90()
    {
        PulseIqInsightsService.ClampDays(1).Should().Be(7);
        PulseIqInsightsService.ClampDays(7).Should().Be(7);
        PulseIqInsightsService.ClampDays(8).Should().Be(30);
        PulseIqInsightsService.ClampDays(31).Should().Be(90);
        PulseIqInsightsService.ClampDays(5000).Should().Be(90);
    }

    // ---------------------------------------------------------------- A3 no data / low confidence

    [Fact]
    public void Empty_results_and_low_confidence_are_listed_and_a_normal_answer_is_not()
    {
        var r = Build(new[]
        {
            Row("t1", "Heroes with kryptonite allergy", 1, quality: AnswerQuality.NoData, reason: AnswerQuality.EmptyResult),
            Row("t2", "Heroes with kryptonite allergy", 2, quality: AnswerQuality.NoData, reason: AnswerQuality.EmptyResult),
            Row("t3", "Something vague about power", 2, quality: AnswerQuality.LowConfidence, reason: AnswerQuality.LowConfidenceReason),
            Row("t4", "Who is the strongest hero?", 1),
        });
        r.NeedsAttention.Should().HaveCount(2);
        r.NeedsAttention[0].Should().BeEquivalentTo(new { Question = "Heroes with kryptonite allergy", Reason = "empty_result", Count = 2 }, o => o.ExcludingMissingMembers());
        r.NeedsAttention[1].Reason.Should().Be("low_confidence");
        r.NeedsAttention.Select(a => a.Question).Should().NotContain(q => q.Contains("strongest"));
        r.Totals.NoData.Should().Be(2);
        r.Totals.LowConfidence.Should().Be(1);
    }

    [Fact]
    public void Quality_is_classed_from_the_answer_figures_and_the_routers_confidence()
    {
        AnswerQuality.Classify(new AnswerBasis { Figures = new AnswerFigures { Rows = 0 } }, 0.9f).Should().Be((AnswerQuality.NoData, AnswerQuality.EmptyResult));
        AnswerQuality.Classify(new AnswerBasis { Shown = 0 }, 0.9f).Should().Be((AnswerQuality.NoData, AnswerQuality.EmptyResult));
        AnswerQuality.Classify(new AnswerBasis { Figures = new AnswerFigures { Rows = 12 } }, 0.9f).Quality.Should().Be(AnswerQuality.Ok);
        AnswerQuality.Classify(null, 0.3f).Should().Be((AnswerQuality.LowConfidence, AnswerQuality.LowConfidenceReason));
        AnswerQuality.Classify(null, 0f).Quality.Should().Be(AnswerQuality.Ok); // not recorded is not "low"
    }

    [Fact]
    public void An_answer_whose_only_table_is_empty_is_no_data_and_one_with_rows_is_not()
    {
        static FormatTableDto Table(int rows) => new()
        {
            Data = new() { Columns = new() { "id" }, Rows = Enumerable.Range(0, rows).Select(i => new List<string> { i.ToString() }).ToList() },
        };
        var empty = new FormatCompoundBaseDto[] { Table(0) };
        var nested = new FormatCompoundBaseDto[] { new FormatTabsDto { Data = new() { Table(0) } } };
        var filled = new FormatCompoundBaseDto[] { Table(0), Table(3) };
        AnswerQuality.Classify(null, 0.9, empty).Should().Be((AnswerQuality.NoData, AnswerQuality.EmptyResult));
        AnswerQuality.Classify(null, 0.9, nested).Quality.Should().Be(AnswerQuality.NoData);
        AnswerQuality.Classify(null, 0.9, filled).Quality.Should().Be(AnswerQuality.Ok);
        AnswerQuality.Classify(null, 0.9, Array.Empty<FormatCompoundBaseDto>()).Quality.Should().Be(AnswerQuality.Ok);
    }

    // ---------------------------------------------------------------- A4 feedback

    [Fact]
    public void Thumbs_down_is_listed_with_its_comment_and_thumbs_up_is_not()
    {
        var r = Build(new[] { Row("t1", "x question", 1) }, new[]
        {
            new AnswerFeedbackDoc { Key = "f1", Question = "Why is revenue empty?", Rating = "down", Comment = "Numbers missing", Status = "new", CreatedAt = Now.AddDays(-1), UserId = 77 },
            new AnswerFeedbackDoc { Key = "f2", Question = "Great answer", Rating = "up", Comment = "thanks", CreatedAt = Now.AddDays(-1) },
            new AnswerFeedbackDoc { Key = "f3", Question = "Too old", Rating = "down", CreatedAt = Now.AddDays(-60) },
        });
        r.Feedback.Should().ContainSingle();
        r.Feedback[0].Comment.Should().Be("Numbers missing");
        r.Feedback[0].Status.Should().Be("new");
        r.Totals.ThumbsDown.Should().Be(1);
        JsonSerializer.Serialize(r).Should().NotContain("77"); // who rated is never part of the insights
    }

    // ---------------------------------------------------------------- A5 glossary gaps

    [Fact]
    public void Terms_missing_from_the_glossary_are_suggested_and_defined_ones_are_not()
    {
        var glossary = "# Glossary\n**Strength**: how strong a hero is.\n**Publisher**: who owns the hero.";
        var r = Build(new[]
        {
            Row("t1", "What is the average Kryptonite exposure per hero?", 1),
            Row("t2", "Which hero has kryptonite exposure above 5?", 2),
            Row("t3", "Strength of each publisher", 2),
        }, glossary: glossary);
        var terms = r.GlossaryGaps.Select(g => g.Term).ToList();
        terms.Should().Contain("kryptonite").And.Contain("exposure");
        terms.Should().NotContain("strength").And.NotContain("publisher");
        r.GlossaryGaps.Single(g => g.Term == "kryptonite").Count.Should().Be(2);
        r.GlossaryGaps.Single(g => g.Term == "kryptonite").Example.Should().Contain("Kryptonite");
        // case-insensitive, whole words only
        Build(new[] { Row("t1", "Show KRYPTONITE", 1) }, glossary: "kryptonite is a mineral").GlossaryGaps.Should().BeEmpty();
    }

    // ---------------------------------------------------------------- A7 / A8 privacy

    [Fact]
    public void An_unshared_personal_thread_is_counted_but_never_linked_and_a_shared_one_links_through()
    {
        var r = Build(new[]
        {
            Row("private-thread", "Which hero is the strongest?", 1, canOpen: false),
            Row("shared-thread", "Which hero is the strongest?", 2, canOpen: true),
            Row("private-only", "Obscure question about gadgets", 1, canOpen: false, quality: AnswerQuality.NoData, reason: AnswerQuality.EmptyResult),
        });
        r.Totals.Questions.Should().Be(3);
        r.TopQuestions.Single(t => t.Question.Contains("strongest")).Count.Should().Be(2);
        r.TopQuestions.Single(t => t.Question.Contains("strongest")).Link!.ThreadId.Should().Be("shared-thread");
        r.TopQuestions.Single(t => t.Question.Contains("gadgets")).Link.Should().BeNull();
        r.NeedsAttention.Single().Link.Should().BeNull();
        var json = JsonSerializer.Serialize(r);
        json.Should().NotContain("private-thread").And.NotContain("private-only");
    }

    [Fact]
    public void Feedback_links_only_to_threads_the_reader_may_open()
    {
        var fb = new[]
        {
            new AnswerFeedbackDoc { Key = "f1", Question = "q1", Rating = "down", ThreadId = "mine", AnswerId = "a1", CreatedAt = Now.AddDays(-1) },
            new AnswerFeedbackDoc { Key = "f2", Question = "q2", Rating = "down", ThreadId = "theirs", AnswerId = "a2", CreatedAt = Now.AddDays(-2) },
            new AnswerFeedbackDoc { Key = "f3", Question = "q3", Rating = "down", CreatedAt = Now.AddDays(-3) },
        };
        var r = Build(Array.Empty<InsightRow>(), fb, openable: new[] { "mine" });
        r.Feedback.Single(f => f.Key == "f1").Link.Should().Be(new InsightLink("mine", "a1"));
        r.Feedback.Single(f => f.Key == "f2").Link.Should().BeNull();
        r.Feedback.Single(f => f.Key == "f3").Link.Should().BeNull();
        JsonSerializer.Serialize(r).Should().NotContain("theirs");
    }

    // ---------------------------------------------------------------- trend over time, text cleanup

    [Fact]
    public void The_trend_over_time_counts_questions_and_problems_per_day_or_week()
    {
        var r = Build(new[]
        {
            Row("t1", "q one", 0.2), Row("t2", "q two", 0.3, quality: AnswerQuality.NoData, reason: AnswerQuality.EmptyResult), Row("t3", "q three", 3),
        }, days: 7);
        r.Trend.Sum(p => p.Questions).Should().Be(3);
        r.Trend.Sum(p => p.Problems).Should().Be(1);
        Build(Array.Empty<InsightRow>(), days: 90).Trend.Count.Should().BeLessThan(20);
    }

    [Fact]
    public void A_leading_product_mention_and_markup_are_removed_from_the_question()
    {
        AnswerInsightsBuilder.CleanQuestion("@Superhero What is the <b>strongest</b> hero?").Should().Be("What is the strongest hero?");
        AnswerInsightsBuilder.GroupKey("The strongest heroes").Should().Be(AnswerInsightsBuilder.GroupKey("strongest hero"));
    }
}
