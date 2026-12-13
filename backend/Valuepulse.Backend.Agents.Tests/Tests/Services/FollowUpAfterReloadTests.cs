using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Service;
using Xunit;

namespace Valuepulse.Backend.Agents.Tests.Tests.Services;

/// <summary>After a page reload the product analyst gets the chat's previous question back (spec step 5).</summary>
public class FollowUpAfterReloadTests
{
    private const string Question = "How many flights were cancelled in total?";

    private static string Route(long productId, params string[] targets) =>
        PulseSupervisor.HistoryRoute(targets, productId.ToString(), "Flights");

    [Fact]
    public void TheLastQuestionIsRestoredForTheSameProduct() =>
        Assert.Equal(Question, FollowUpContext.RestoredQuestion(Question, Route(295, PulseSupervisor.Product), 295, "Flights"));

    [Theory]
    [InlineData(29)]
    [InlineData(2950)]
    public void NothingIsRestoredFromAnotherProduct(long productId) =>
        Assert.Null(FollowUpContext.RestoredQuestion(Question, Route(295, PulseSupervisor.Product), productId, "Other"));

    // a chat pinned with "@Product" saves no route: the mention says which product was asked
    [Fact]
    public void AnUnroutedTurnIsRestoredWhenItMentionsTheProduct() =>
        Assert.NotNull(FollowUpContext.RestoredQuestion("@US Airline Operations 360  " + Question, FollowUpContext.UnroutedTurn, 295, "US Airline Operations 360"));

    [Theory]
    [InlineData("How many flights were cancelled?", "Flights")]
    [InlineData("@Flights 360 how many were cancelled?", "Flights")]
    [InlineData("@FlightsArchive how many were cancelled?", "Flights")]
    public void AnUnroutedTurnAboutSomethingElseIsNotRestored(string question, string product) =>
        Assert.Null(FollowUpContext.RestoredQuestion(question, FollowUpContext.UnroutedTurn, 295, product));

    [Fact]
    public void NothingIsRestoredFromAWebAnswerOrAnEmptyChat()
    {
        Assert.Null(FollowUpContext.RestoredQuestion("@Flights in the news?", Route(295, PulseSupervisor.Web), 295, "Flights"));
        Assert.Null(FollowUpContext.RestoredQuestion(null, null, 295, "Flights"));
    }
}
