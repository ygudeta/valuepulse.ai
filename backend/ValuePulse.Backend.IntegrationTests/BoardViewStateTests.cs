using System.Text.Json;
using FluentAssertions;
using ValuePulse.Backend.API.Services.BoardDelivery;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>A41: a saved view keeps only board state, and a delivery reads its filters the way the board does.</summary>
    public class BoardViewStateTests
    {
        private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();

        [Fact]
        public void Only_page_filters_and_drill_are_kept()
        {
            var state = BoardDeliveryService.CleanState(Json("""{"page":"p1","drill":"w1.abc","token":"secret","user":{"id":1},"filters":{"f1":["West"],"f2":{"min":"2025-01-01","max":null,"x":1}}}"""));
            state.Should().Contain("\"page\":\"p1\"").And.Contain("\"drill\":\"w1.abc\"").And.Contain("West");
            state.Should().NotContain("secret").And.NotContain("user").And.NotContain("\"x\"");
        }

        [Fact]
        public void A_missing_state_is_an_empty_object() =>
            BoardDeliveryService.CleanState(null).Should().Be("{}");

        [Fact]
        public void A_state_over_the_limit_is_refused()
        {
            var big = string.Join(",", Enumerable.Range(0, 50).Select(i => $"\"f{i}\":[{string.Join(",", Enumerable.Range(0, 200).Select(j => $"\"{new string('v', 20)}{j}\""))}]"));
            var act = () => BoardDeliveryService.CleanState(Json("{\"filters\":{" + big + "}}"));
            act.Should().Throw<DeliveryException>().Which.Status.Should().Be(400);
        }

        [Fact]
        public void Filters_become_the_board_filter_format()
        {
            var f = BoardDeliveryService.FiltersOf("""{"filters":{"a":["West","East"],"b":{"min":10,"max":"20"},"c":[],"d":{"min":null}}}""");
            f["a"].Should().Equal("West", "East");
            f["b"].Should().Equal(">=10", "<=20");
            f.Should().NotContainKey("c").And.NotContainKey("d");
        }

        [Fact]
        public void No_filters_means_the_board_default() =>
            BoardDeliveryService.FiltersOf("{}").Should().BeEmpty();
    }
}
