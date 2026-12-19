using FluentAssertions;
using ValuePulse.Backend.API.Service.Jobs;
using ValuePulse.Backend.Models.Graph;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The AI classifier reads a column, works for minutes, then writes it back. A description a person saved meanwhile
/// (e.g. right after a refresh found a new table) must survive that write.
/// </summary>
public class ColumnPersonEditsTests
{
    [Fact]
    public void Description_a_person_saved_during_the_ai_run_is_kept()
    {
        var read = new ColumnVertex { Key = "c1", Name = "region", Description = null, Stewardship = new ColumnStewardship { DescriptionBy = "ai" } };
        var stored = new ColumnVertex
        {
            Key = "c1", Name = "region", Description = "region the order ships to",
            Stewardship = new ColumnStewardship { DescriptionBy = "person", DescriptionByName = "Ann" },
        };

        TablePipelineService.KeepPersonEdits(read, stored);

        read.Description.Should().Be("region the order ships to");
        read.Stewardship!.PersonDescribed.Should().BeTrue();
        read.Stewardship.DescriptionByName.Should().Be("Ann");
    }

    [Fact]
    public void Person_value_meanings_and_facts_are_kept()
    {
        var read = new ColumnVertex
        {
            Key = "c1", Name = "status",
            Values = new() { new ColumnValueEntry { Value = "B", Meaning = "draft", MeaningBy = "ai" } },
            Facts = new ColumnFacts { Label = "AI label", By = "ai" },
        };
        var stored = new ColumnVertex
        {
            Key = "c1", Name = "status",
            Values = new() { new ColumnValueEntry { Value = "B", Meaning = "loan not paid", MeaningBy = "person" } },
            Facts = new ColumnFacts { Label = "Status", By = "person" },
        };

        TablePipelineService.KeepPersonEdits(read, stored);

        read.Values![0].Meaning.Should().Be("loan not paid");
        read.Values[0].MeaningBy.Should().Be("person");
        read.Facts!.Label.Should().Be("Status");
    }

    [Fact]
    public void Ai_values_on_the_stored_copy_do_not_replace_the_run()
    {
        var read = new ColumnVertex { Key = "c1", Name = "qty", Description = "old", Stewardship = new ColumnStewardship { DescriptionBy = "ai" } };
        var stored = new ColumnVertex { Key = "c1", Name = "qty", Description = "other ai text", Stewardship = new ColumnStewardship { DescriptionBy = "ai" } };

        TablePipelineService.KeepPersonEdits(read, stored);
        TablePipelineService.KeepPersonEdits(read, null);

        read.Description.Should().Be("old");
        read.Stewardship!.PersonDescribed.Should().BeFalse();
    }
}
