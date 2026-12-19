using FluentAssertions;
using ValuePulse.Backend.API.Services.BoardDelivery;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>A26: the median reference line in the exported deck.</summary>
    public class DeckMedianTests
    {
        [Fact]
        public void An_even_count_takes_the_mean_of_the_two_middle_values() =>
            BoardDeck.Median(new double[] { 10, 20, 30, 40 }).Should().Be(25);

        [Fact]
        public void An_odd_count_takes_the_middle_value() =>
            BoardDeck.Median(new double[] { 1, 3, 5 }).Should().Be(3);
    }
}
