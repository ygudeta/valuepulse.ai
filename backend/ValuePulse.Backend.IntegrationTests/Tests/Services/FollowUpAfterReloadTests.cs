using FluentAssertions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Service;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>After a page reload the product analyst gets the chat's previous question back (spec step 5).</summary>
public class FollowUpAfterReloadTests
{
    private const string Question = "How many flights were cancelled in total?";

    private static string Route(long productId, params string[] targets) =>
        PulseSupervisor.HistoryRoute(targets, productId.ToString(), "Flights");

    [Fact]
    public void The_last_question_is_restored_for_the_same_product() =>
        FollowUpContext.RestoredQuestion(Question, Route(295, PulseSupervisor.Product), 295, "Flights").Should().Be(Question);

    [Theory]
    [InlineData(29)]
    [InlineData(2950)]
    public void Nothing_is_restored_from_another_product(long productId) =>
        FollowUpContext.RestoredQuestion(Question, Route(295, PulseSupervisor.Product), productId, "Other").Should().BeNull();

    // a chat pinned with "@Product" saves no route: the mention says which product was asked
    [Fact]
    public void An_unrouted_turn_is_restored_when_it_mentions_the_product() =>
        FollowUpContext.RestoredQuestion("@US Airline Operations 360  " + Question, FollowUpContext.UnroutedTurn, 295, "US Airline Operations 360")
            .Should().NotBeNull();

    [Theory]
    [InlineData("How many flights were cancelled?", "Flights")]
    [InlineData("@Flights 360 how many were cancelled?", "Flights")]
    [InlineData("@FlightsArchive how many were cancelled?", "Flights")]
    public void An_unrouted_turn_about_something_else_is_not_restored(string question, string product) =>
        FollowUpContext.RestoredQuestion(question, FollowUpContext.UnroutedTurn, 295, product).Should().BeNull();

    [Fact]
    public void Nothing_is_restored_from_a_web_answer_or_an_empty_chat()
    {
        FollowUpContext.RestoredQuestion("@Flights in the news?", Route(295, PulseSupervisor.Web), 295, "Flights").Should().BeNull();
        FollowUpContext.RestoredQuestion(null, null, 295, "Flights").Should().BeNull();
    }
}
