using FluentAssertions;
using ValuePulse.Backend.API.Service;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A short follow-up ("and by month") keeps the previous question's filters ("How many flights were cancelled?"), and a
/// follow-up that changes the subject ("and total flights by month") does not. Pure text rules; no model, no database.
/// </summary>
public class FollowUpKeepsFiltersTests
{
    private const string Cancelled = "SELECT COUNT(*) AS cancelled_flights FROM flights WHERE cancelled = 1";
    private const string MonthlyAll = "SELECT DATE_TRUNC(flight_date, MONTH) AS month, COUNT(*) AS flights FROM flights GROUP BY month ORDER BY month";
    private const string MonthlyCancelled = "SELECT DATE_TRUNC(f.flight_date, MONTH) AS month, COUNT(*) AS flights FROM flights f WHERE f.cancelled = 1 GROUP BY month ORDER BY month";

    [Theory]
    [InlineData("and by month")]
    [InlineData("And by month?")]
    [InlineData("what about by carrier")]
    [InlineData("by month")]
    public void Short_follow_ups_without_a_measure_are_elliptical(string question) =>
        FollowUpContext.IsElliptical(question).Should().BeTrue();

    [Theory]
    [InlineData("and total flights by month")]
    [InlineData("How many flights were cancelled in total?")]
    [InlineData("and the average delay for all flights")]
    [InlineData("Show me delays by carrier for the whole of last year in the dataset please")]
    [InlineData("")]
    public void Questions_with_their_own_measure_or_subject_are_not_elliptical(string question) =>
        FollowUpContext.IsElliptical(question).Should().BeFalse();

    [Fact]
    public void Where_predicates_ignore_aliases_case_and_spacing()
    {
        FollowUpContext.WherePredicates("SELECT 1 FROM flights f WHERE F.Cancelled  =  1 AND f.year = 2024 GROUP BY 1")
            .Should().BeEquivalentTo("cancelled=1", "year=2024");
        FollowUpContext.WherePredicates("SELECT COUNT(*) FROM flights").Should().BeEmpty();
    }

    // A8: cancelled, then "and by month": the monthly query without the filter is caught, the one with it is accepted
    [Fact]
    public void And_by_month_that_drops_the_cancelled_filter_is_sent_back()
    {
        var problem = FollowUpContext.KeepFiltersProblem("and by month", Cancelled, MonthlyAll);
        problem.Should().NotBeNull();
        problem.Should().Contain("cancelled=1").And.Contain(Cancelled);
    }

    [Fact]
    public void And_by_month_that_keeps_the_cancelled_filter_is_accepted() =>
        FollowUpContext.KeepFiltersProblem("and by month", Cancelled, MonthlyCancelled).Should().BeNull();

    // A4: the user changes the subject, so the old filter is not forced back in
    [Fact]
    public void And_total_flights_by_month_may_drop_the_cancelled_filter() =>
        FollowUpContext.KeepFiltersProblem("and total flights by month", Cancelled, MonthlyAll).Should().BeNull();

    // a filter the follow-up replaces ("and for 2023" after 2022) is not a dropped filter
    [Fact]
    public void A_replaced_filter_is_not_reported_as_dropped()
    {
        var prev = "SELECT COUNT(*) FROM flights WHERE cancelled = 1 AND year = 2022";
        var next = "SELECT COUNT(*) FROM flights WHERE cancelled = 1 AND year = 2023";
        FollowUpContext.KeepFiltersProblem("and for 2023", prev, next).Should().BeNull();
        // but losing the cancelled filter while changing the year is still caught
        FollowUpContext.DroppedPredicates(prev, "SELECT COUNT(*) FROM flights WHERE year = 2023").Should().BeEquivalentTo("cancelled=1");
    }

    [Fact]
    public void A_self_contained_question_with_no_previous_query_is_left_alone()
    {
        FollowUpContext.KeepFiltersProblem("How many flights were cancelled in total?", null, Cancelled).Should().BeNull();
        FollowUpContext.KeepFiltersProblem("and by month", null, MonthlyAll).Should().BeNull();
        FollowUpContext.KeepFiltersProblem("and by month", "SELECT COUNT(*) FROM flights", MonthlyAll).Should().BeNull();
    }

    [Fact]
    public void The_prompt_carries_the_previous_question_and_its_sql_with_the_keep_unless_replaced_rule()
    {
        var line = FollowUpContext.PreviousLine("and by month", "How many flights were cancelled in total?", Cancelled,
            "Follow-up in a chat.", " Carry over its subject, period and filters unless this question replaces them.");
        line.Should().Contain("How many flights were cancelled in total?")
            .And.Contain("Previous SQL (keep its WHERE filters unless this question replaces them): " + Cancelled)
            .And.Contain("unless this question replaces them");
    }

    // unchanged wording when only the question is known (as before the fix)
    [Fact]
    public void The_prompt_without_a_previous_query_is_as_before() =>
        FollowUpContext.PreviousLine("and by month", "How many flights were cancelled in total?", null, "Follow-up in a chat.", " Carry.")
            .Should().Be("\n(Follow-up in a chat. Previous question: \"How many flights were cancelled in total?\". Carry.)");

    // A6: a first, self-contained question adds nothing to the prompt
    [Fact]
    public void A_first_self_contained_question_adds_nothing() =>
        FollowUpContext.PreviousLine("How many flights were cancelled in total?", null, null, "Follow-up in a chat.", " Carry.").Should().BeEmpty();

    // A5: reconnect, no previous turn: the prompt asks the model to say what it assumed
    [Fact]
    public void An_elliptical_question_with_no_previous_turn_asks_for_the_assumption_to_be_stated()
    {
        var line = FollowUpContext.PreviousLine("and by month", null, null, "Follow-up in a chat.", " Carry.");
        line.Should().Contain("earlier question is not available").And.Contain("reading");
        FollowUpContext.NoEarlierQuestion.Should().Contain("No earlier question was available");
    }

    // the SQL is only carried when it answered the immediately preceding user turn
    [Fact]
    public void Previous_sql_is_used_only_when_it_answered_the_previous_user_turn()
    {
        var state = new Valuepulse.Backend.Agents.Pipeline.SqlContext { LastExecutedSql = Cancelled, LastExecutedSqlQuestion = "How many flights were cancelled in total?" };
        AgentOrchestrator.PreviousTurnSql(state, "How many flights were cancelled in total?").Should().Be(Cancelled);
        // a general-chat turn came in between: the stored SQL belongs to an older turn
        AgentOrchestrator.PreviousTurnSql(state, "thanks, what can you do?").Should().BeNull();
        AgentOrchestrator.PreviousTurnSql(state, null).Should().BeNull();
        AgentOrchestrator.PreviousTurnSql(null, "x").Should().BeNull();
    }
}
