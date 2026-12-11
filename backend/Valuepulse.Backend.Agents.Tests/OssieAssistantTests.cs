using FluentAssertions;
using Valuepulse.Backend.Agents.Ossie;
using ValuePulse.Backend.Models.Graph;

namespace Valuepulse.Backend.Agents.Tests;

public class OssieAssistantTests
{
    private const string Current = """
        version: 0.3.0.dev0
        name: flights_model
        datasets:
          - name: flights
            source: airline.ops.flights
            primary_key: [flight_id]
            fields:
              - name: flight_id
                expression:
                  sql: flight_id
                nonportable_extensions:
                  - vendor_name: VALUEPULSE
                    data:
                      role: column
              - name: dep_delay
                expression:
                  sql: dep_delay
        """;

    private const string Revised = """
        version: 0.3.0.dev0
        name: flights_model
        datasets:
          - name: flights
            source: airline.ops.flights
            primary_key: [flight_id]
            fields:
              - name: flight_id
                expression:
                  sql: flight_id
                nonportable_extensions:
                  - vendor_name: VALUEPULSE
                    data:
                      role: column
              - name: dep_delay
                expression:
                  sql: dep_delay
                description: Departure delay in minutes
        """;

    private static OssieAssistRequest Request(string prompt = "Describe every field") => new()
    {
        Yaml = Current,
        Prompt = prompt,
        Selection = "- name: dep_delay",
        Tables = new()
        {
            new OssieAssistTable("airline.ops.flights", "DATABRICKS", new List<ColumnVertex>
            {
                new() { Name = "flight_id", DataType = "bigint", IsPrimaryKey = true },
                new() { Name = "dep_delay", DataType = "int", Description = "minutes late at departure", DataProfile = new ColumnDataProfile { Distinct = 310, Min = "-12", Max = "487" } },
            }),
        },
    };

    private static List<OssieIssue> Check(string yaml) => OssieValidator.Validate(yaml).Issues;

    [Fact]
    public void Prompt_carries_rules_tables_document_selection_and_request()
    {
        var prompt = OssieAssistant.BuildPrompt(Request("Add an on-time rate metric"));
        prompt.Should().Contain("Never remove or alter the VALUEPULSE extensions");
        prompt.Should().Contain("airline.ops.flights (DATABRICKS)");
        prompt.Should().Contain("dep_delay int | 310 distinct, -12..487 | — minutes late at departure");
        prompt.Should().Contain("flight_id bigint | PK");
        prompt.Should().Contain("source: airline.ops.flights");
        prompt.Should().Contain("The person selected this part");
        prompt.Should().Contain("Request: Add an on-time rate metric");
        prompt.Should().Contain("SUMMARY:");
    }

    [Fact]
    public void ParseReply_reads_summary_and_fenced_yaml()
    {
        var (yaml, summary) = OssieAssistant.ParseReply($"SUMMARY: Described dep_delay.\n```yaml\n{Revised}\n```\n");
        summary.Should().Be("Described dep_delay.");
        yaml.Should().StartWith("version: 0.3.0.dev0");
        yaml.Should().Contain("Departure delay in minutes");
        OssieValidator.Validate(yaml).IsValid.Should().BeTrue();
    }

    [Fact]
    public void ParseReply_accepts_bare_yaml_and_rejects_prose()
    {
        var (yaml, summary) = OssieAssistant.ParseReply("Here you go:\n" + Revised);
        yaml.Should().StartWith("version:");
        summary.Should().Be("Here you go:");

        var (none, why) = OssieAssistant.ParseReply("I can't do that without the table.");
        none.Should().BeEmpty();
        why.Should().Contain("can't");
    }

    [Fact]
    public async Task Valid_reply_is_returned_after_one_call()
    {
        var calls = new List<string>();
        var result = await OssieAssistant.RunAsync(Request(), (p, _) =>
        {
            calls.Add(p);
            return Task.FromResult($"SUMMARY: Described dep_delay.\n```yaml\n{Revised}\n```");
        }, Check);

        calls.Should().HaveCount(1);
        result.Attempts.Should().Be(1);
        result.Summary.Should().Be("Described dep_delay.");
        result.Yaml.Should().Contain("Departure delay in minutes");
        result.Issues.Should().NotContain(i => i.Severity == OssieIssue.Error);
    }

    [Fact]
    public async Task Invalid_reply_is_repaired_once_with_the_errors()
    {
        // first reply: a relationship to a dataset that doesn't exist and a bad cardinality
        var broken = Revised + "\n" + """
            relationships:
              - name: flights_to_nowhere
                from: flights
                to: carriers
                from_columns: [carrier_code]
                to_columns: [code]
                cardinality: ManyToMany
            """;
        var calls = new List<string>();
        var result = await OssieAssistant.RunAsync(Request("Check the relationships"), (p, _) =>
        {
            calls.Add(p);
            return Task.FromResult(calls.Count == 1
                ? $"SUMMARY: Added a relationship.\n```yaml\n{broken}\n```"
                : $"SUMMARY: Removed the relationship to a missing dataset.\n```yaml\n{Revised}\n```");
        }, Check);

        calls.Should().HaveCount(2);
        calls[1].Should().Contain("validation errors").And.Contain("relationships[0]");
        result.Attempts.Should().Be(2);
        result.Yaml.Should().NotContain("flights_to_nowhere");
        result.Summary.Should().Be("Removed the relationship to a missing dataset.");
        result.Issues.Should().NotContain(i => i.Severity == OssieIssue.Error);
    }

    [Fact]
    public async Task Repair_that_is_worse_keeps_the_first_reply_and_its_errors()
    {
        var broken = Revised.Replace("source: airline.ops.flights", "source: airline.ops.flights\n    bogus_key: 1");
        var result = await OssieAssistant.RunAsync(Request(), (_, _) => Task.FromResult("no yaml this time"), Check);
        result.Yaml.Should().Be(Current); // no document at all: nothing changes
        result.Issues.Should().ContainSingle(i => i.Severity == OssieIssue.Warning);

        var n = 0;
        result = await OssieAssistant.RunAsync(Request(), (_, _) => Task.FromResult(++n == 1 ? $"```yaml\n{broken}\n```" : "still nothing"), Check);
        n.Should().Be(2);
        result.Yaml.Should().Contain("bogus_key");
        result.Issues.Should().Contain(i => i.Severity == OssieIssue.Error);
    }

    [Fact]
    public async Task Dropping_valuepulse_extensions_is_flagged()
    {
        var stripped = string.Join("\n", Revised.Split('\n')
            .Where(l => !l.Contains("nonportable_extensions") && !l.Contains("vendor_name") && !l.TrimStart().StartsWith("data:") && !l.Contains("role: column")));
        stripped.Should().NotContain("VALUEPULSE");

        var result = await OssieAssistant.RunAsync(Request(), (_, _) => Task.FromResult($"```yaml\n{stripped}\n```"), Check);
        result.Issues.Should().Contain(i => i.Path == "nonportable_extensions" && i.Severity == OssieIssue.Warning);
    }

    [Fact]
    public async Task Large_documents_ask_for_only_the_changes_and_merge_them()
    {
        // pad the document past the threshold with a long description
        var big = Current.Replace("name: flights_model", "name: flights_model\ndescription: " + new string('x', OssieAssistant.PartialThreshold));
        var request = Request("Describe dep_delay");
        request.Yaml = big;
        string? prompt = null;
        var result = await OssieAssistant.RunAsync(request, (p, _) =>
        {
            prompt = p;
            return Task.FromResult("""
                SUMMARY: Described dep_delay.
                ```yaml
                datasets:
                  - name: flights
                    source: airline.ops.flights
                    primary_key: [flight_id]
                    fields:
                      - name: flight_id
                        expression:
                          sql: flight_id
                        nonportable_extensions:
                          - vendor_name: VALUEPULSE
                            data:
                              role: column
                      - name: dep_delay
                        expression:
                          sql: dep_delay
                        description: Departure delay in minutes
                ```
                """);
        }, Check);

        prompt.Should().Contain("ONLY the root keys you changed");
        result.Attempts.Should().Be(1);
        result.Yaml.Should().Contain("Departure delay in minutes").And.Contain("name: flights_model").And.Contain(new string('x', 100));
        result.Issues.Should().NotContain(i => i.Severity == OssieIssue.Error);
    }

    [Fact]
    public void Merge_replaces_datasets_by_name_and_other_root_keys()
    {
        var merged = OssieAssistant.MergeOrNull(Current, """
            description: Flight legs
            datasets:
              - name: carriers
                source: airline.ref.carriers
                fields:
                  - name: code
                    expression:
                      sql: code
            """, out _);
        merged.Should().NotBeNull();
        merged!.Should().Contain("description: Flight legs").And.Contain("name: flights").And.Contain("name: carriers").And.Contain("dep_delay");
        OssieAssistant.MergeOrNull(Current, "", out _).Should().BeNull();
    }
}
