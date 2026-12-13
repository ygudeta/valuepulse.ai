using FluentAssertions;
using ValuePulse.Backend.API.Service;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>A follow-up that names a new subject ("and delays by carrier") drops the previous filters; one that only
/// regroups or narrows ("and by month", "only for Delta") keeps them.</summary>
public class FollowUpSubjectChangeTests
{
    [Theory]
    [InlineData("and delays by carrier")]
    [InlineData("and delays by month")]
    [InlineData("now show Lufthansa flights")]
    [InlineData("what about delayed flights by month")]
    public void A_follow_up_with_a_new_subject_is_not_elliptical(string question) =>
        FollowUpContext.IsElliptical(question).Should().BeFalse();

    [Theory]
    [InlineData("and by month")]
    [InlineData("and only for Delta")]
    [InlineData("and for 2023")]
    [InlineData("what about Delta")]
    [InlineData("and in March")]
    public void A_follow_up_that_only_regroups_or_narrows_is_elliptical(string question) =>
        FollowUpContext.IsElliptical(question).Should().BeTrue();

    [Fact]
    public void Guard_does_not_force_old_filters_onto_a_new_subject()
    {
        FollowUpContext.KeepFiltersProblem("and delays by carrier",
                "SELECT COUNT(*) FROM flights WHERE cancelled = 1",
                "SELECT carrier, COUNT(*) FROM flights WHERE delay > 0 GROUP BY carrier")
            .Should().BeNull();
    }
}
