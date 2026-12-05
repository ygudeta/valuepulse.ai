using ValuePulse.Backend.API.Service;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Ontology-traced follow-ups: "Split that by thrombosis grade" was planned as Patient (no filter, all 1,238) -> Special
/// Examination (thrombosis >= 1) and answered "7 of 806 examinations" although 80 examinations show thrombosis (57/18/5):
/// most examinations have no patient record, so the join silently shrank the set and the subset was shown as the total.
/// </summary>
public class OntologyTracePlanTests
{
    [Fact]
    public void Unfiltered_start_step_is_dropped_so_the_measure_is_counted_on_its_own_entity()
    {
        // Patient (no condition) -> Special Examination (thrombosis >= 1, breakdown by grade)
        OntologyGraphExplorerService.LeadStepsToDrop(new[] { false, true }, null, null).Should().Be(1);
    }

    [Fact]
    public void Several_unconstrained_lead_steps_are_dropped_but_never_the_last()
    {
        OntologyGraphExplorerService.LeadStepsToDrop(new[] { false, false, true }, null, null).Should().Be(2);
        OntologyGraphExplorerService.LeadStepsToDrop(new[] { false }, null, null).Should().Be(0);
        OntologyGraphExplorerService.LeadStepsToDrop(new[] { false, false }, null, null).Should().Be(1);
    }

    [Fact]
    public void A_filtered_start_or_a_ranked_start_is_kept()
    {
        // Special Examination (thrombosis >= 1) -> Patient: the start carries the condition
        OntologyGraphExplorerService.LeadStepsToDrop(new[] { true, false }, null, null).Should().Be(0);
        // "which customers placed the most orders": Customer (step 1, unfiltered) is ranked by Orders (step 2)
        OntologyGraphExplorerService.LeadStepsToDrop(new[] { false, true }, 1, 2).Should().Be(0);
    }

    [Fact]
    public void A_join_that_leaves_rows_out_is_reported_as_partial_never_as_a_total()
    {
        // Special Examination (80 with thrombosis) -> Patient: only 7 of them have a patient record
        var note = OntologyGraphExplorerService.CoverageNote("Patient", "Special Examination", "", 80, 7, null, 7);
        note.Should().Contain("73 of the 80 Special Examination rows have no matching Patient");
        note.Should().Contain("not a total");

        // Patient -> Special Examination (thrombosis >= 1): 80 exist, 7 reached
        var own = OntologyGraphExplorerService.CoverageNote("Special Examination", "Patient", "Thrombosis at least 1", 1238, 1238, 80, 7);
        own.Should().Contain("80 Special Examination rows with Thrombosis at least 1 exist, but only 7 are reached from Patient");
    }

    [Fact]
    public void A_complete_join_has_no_coverage_note()
    {
        OntologyGraphExplorerService.CoverageNote("Patient", "Special Examination", "", 80, 80, null, 75).Should().BeNull();
        OntologyGraphExplorerService.CoverageNote("Special Examination", "Patient", "x", 10, 10, 80, 80).Should().BeNull();
    }
}

/// <summary>DecisionIQ template mapping: entity names match hints on whole words ("labor" is not "laboratory").</summary>
public class DecisionIqNameMatchTests
{
    [Theory]
    [InlineData("labor", "Laboratory", false)]
    [InlineData("crew", "Crew Member", true)]
    [InlineData("flight", "flight_legs", true)]
    [InlineData("flights", "Flight", true)]
    [InlineData("shift", "ShiftAssignment", true)]
    [InlineData("leg", "Legal Entity", false)]
    public void Words_match_on_whole_words_only(string hint, string name, bool expected) =>
        ValuePulse.Backend.API.Services.DecisionIq.DecisionIqService.WordsMatch(hint, name).Should().Be(expected);
}
