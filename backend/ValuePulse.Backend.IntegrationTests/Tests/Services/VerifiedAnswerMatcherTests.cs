using FluentAssertions;
using ValuePulse.Backend.API.Hubs;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Verified answers (A5): the match / non-match table. The matcher is pure, so these run without a database.</summary>
public class VerifiedAnswerMatcherTests
{
    private static readonly IReadOnlyList<IReadOnlyList<string>> Entries = new List<IReadOnlyList<string>>
    {
        new List<string> { "Which superheroes have the highest strength?", "top superheroes by strength" },
    };

    [Theory]
    [InlineData("SELECT * INTO factory_test_copy FROM superhero")]
    [InlineData("select name into tmp from superhero")]
    [InlineData("CREATE TABLE x AS SELECT * FROM superhero")]
    [InlineData("SELECT * FROM superhero FOR UPDATE")]
    [InlineData("SELECT nextval('s')")]
    [InlineData("SELECT pg_sleep(10)")]
    [InlineData("DELETE FROM superhero")]
    public void Sql_that_writes_or_locks_is_refused(string sql) => VerifiedAnswerService.WritesOrLocks(sql).Should().BeTrue();

    [Theory]
    [InlineData("SELECT superhero_name, strength FROM superhero ORDER BY strength DESC LIMIT 10")]
    [InlineData("SELECT 'into the wild' AS t, updated_at FROM superhero -- into")]
    [InlineData("WITH t AS (SELECT * FROM superhero) SELECT count(*) FROM t")]
    public void Plain_reads_are_allowed(string sql) => VerifiedAnswerService.WritesOrLocks(sql).Should().BeFalse();

    private static VerifiedMatchKind Kind(string? asked) => VerifiedAnswerMatcher.Match(asked, Entries).Kind;

    [Theory]
    [InlineData("Which superheroes have the highest strength?")]
    [InlineData("which superheroes have the highest strength")]
    [InlineData("Which superheroes have the highest strength??")]
    [InlineData("top superheroes by strength")]
    [InlineData("Top superheroes by strength.")]
    public void Listed_questions_and_case_or_punctuation_variants_are_verified(string asked) => Kind(asked).Should().Be(VerifiedMatchKind.Verified);

    [Theory]
    [InlineData("Which superheroes have the highest strength from Marvel?")]   // extra filter
    [InlineData("Which superheroes have the highest strength with blue eyes?")] // extra filter
    [InlineData("Which superheroes have the highest strength by publisher?")]  // different grouping
    [InlineData("Which superheroes had the highest strength last year?")]      // period added
    [InlineData("Which superheroes have the lowest strength?")]                // opposite meaning
    [InlineData("Which superheroes have the highest speed?")]                  // different metric
    [InlineData("Which villains have the highest strength?")]                  // different entity
    [InlineData("What is the weather today?")]
    [InlineData("")]
    [InlineData(null)]
    public void Different_or_unrelated_questions_get_no_badge_and_no_suggestion(string? asked) => Kind(asked).Should().Be(VerifiedMatchKind.None);

    [Theory]
    [InlineData("Show the strongest superheroes")]
    [InlineData("Who are the strongest superheroes in the data?")]
    public void Same_meaning_but_not_listed_is_only_a_suggestion(string asked) => Kind(asked).Should().Be(VerifiedMatchKind.Near);

    [Fact]
    public void Match_returns_the_index_of_the_entry()
    {
        var two = new List<IReadOnlyList<string>> { new List<string> { "total revenue" }, new List<string> { "Which superheroes have the highest strength?" } };
        var m = VerifiedAnswerMatcher.Match("which superheroes have the highest strength", two);
        m.Kind.Should().Be(VerifiedMatchKind.Verified);
        m.Index.Should().Be(1);
    }
}
