using FluentAssertions;
using Valuepulse.Backend.Agents.Pipeline;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests
{
    /// <summary>What both SQL engines keep from a result for the number popover.</summary>
    public class ResultNoteTests
    {
        private static List<List<object?>> Rows(params object?[][] rows) => rows.Select(r => r.ToList()).ToList();

        [Fact]
        public void A_one_cell_result_gives_the_single_value_and_the_measure()
        {
            var context = new OrchestrationContext();
            context.NoteResult(new[] { "cancelled_flights" }, Rows(new object?[] { "3,066" }));
            context.ResultRows.Should().Be(1);
            context.ResultSingleValue.Should().Be(3066);
            context.ResultMeasureColumns.Should().Equal("cancelled_flights");
            context.ResultMeasureValues.Should().Equal(3066);
        }

        [Fact]
        public void A_table_result_has_no_single_value_and_an_earlier_one_is_not_kept()
        {
            var context = new OrchestrationContext();
            context.NoteResult(new[] { "n" }, Rows(new object?[] { 5 }));
            context.NoteResult(new[] { "airport_code", "cancelled_flights" }, Rows(new object?[] { "ORD", 165 }, new object?[] { "DEN", 155 }));
            context.ResultRows.Should().Be(2);
            context.ResultSingleValue.Should().BeNull();
            context.ResultMeasureColumns.Should().Equal("cancelled_flights");

            context.NoteResult(null, null);
            context.ResultRows.Should().BeNull();
            context.ResultMeasureColumns.Should().BeEmpty();
        }
    }
}
