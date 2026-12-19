using FluentAssertions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Connectors.VectorDB;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Deep research document retrieval (A33 / A10): the app's own saved reports are never quoted as sources, the person's own
/// document is kept among the hits and cited by name, and every passage keeps the origin its access check needs.
/// </summary>
public class DeepResearchDocumentsTests
{
    private static UniversalSearchDocument Chunk(Guid file, string name, int i, string text, bool marked = false)
    {
        var payload = new Dictionary<string, object> { ["workiq_file_id"] = file.ToString(), ["chunk"] = i, ["text"] = text };
        if (marked) payload[DeepResearchDocuments.GeneratedPayloadKey] = DeepResearchDocuments.GeneratedReport;
        return new UniversalSearchDocument { Id = $"WorkIqFile/{file:N}/{i}", Type = "Document", Name = name, Route = $"/workiq/file/{file}", AdditionalPayload = payload };
    }

    [Fact]
    public void SavedReportsAreLeftOutAndTheUsersDocumentIsQuotedByName()
    {
        var mine = Guid.NewGuid();
        var reports = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToList();
        // six saved reports rank above the person's document, three chunks each
        var hits = reports.SelectMany((r, k) => Enumerable.Range(0, 3).Select(i => Chunk(r, $"Why did appearances fall {k}.docx", i, "Earlier report text")))
            .Append(Chunk(mine, "Fleet review 2026.docx", 0, "Maintenance backlog grounded four aircraft in March."))
            .ToList();
        // first three are found by folder (older reports), the rest by the index mark (newer ones)
        var marked = hits.Select(h => reports.IndexOf(DeepResearchDocuments.FileIdOf(h)!.Value) >= 3
            ? Chunk(DeepResearchDocuments.FileIdOf(h)!.Value, h.Name, 0, "Earlier report text", marked: true) : h).ToList();

        var picked = DeepResearchDocuments.Pick(marked, "Why did on-time performance fall?", reports.Take(3).ToHashSet());

        picked.Should().ContainSingle();
        picked[0].Name.Should().Be("Fleet review 2026.docx");
        picked[0].SourceId.Should().Be($"file:{mine}");
        picked[0].Text.Should().Contain("Maintenance backlog");
    }

    [Fact]
    public void OneFileCannotTakeEveryPlaceAndANamedDocumentComesFirst()
    {
        var big = Guid.NewGuid();
        var named = Guid.NewGuid();
        var others = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToList();
        var hits = Enumerable.Range(0, 8).Select(i => Chunk(big, "Ops handbook.docx", i, $"handbook part {i}"))
            .Concat(others.Select((o, k) => Chunk(o, $"Note {k}.docx", 0, $"note {k}")))
            .Append(Chunk(named, "Fleet_review-2026.pdf", 0, "The fleet review says ..."))
            .ToList();

        var picked = DeepResearchDocuments.Pick(hits, "What does the fleet review 2026 say about delays?", new HashSet<Guid>());

        picked.Should().HaveCount(DeepResearchDocuments.MaxFiles);
        picked[0].Name.Should().Be("Fleet_review-2026.pdf");
        picked.Count(p => p.Name == "Ops handbook.docx").Should().Be(1);
        picked.Single(p => p.Name == "Ops handbook.docx").Text.Should().Contain("handbook part 0").And.Contain("handbook part 2").And.NotContain("handbook part 3");
        picked.Select(p => p.SourceId).Should().OnlyHaveUniqueItems().And.AllSatisfy(s => s.Should().StartWith("file:"));
    }

    [Fact]
    public void AFilePassageWithoutAPayloadIdStillCarriesItsFileIdAndUnknownOriginsAreNotQuoted()
    {
        var f = Guid.NewGuid();
        var fromRoute = new UniversalSearchDocument { Name = "Plan.docx", Route = $"/workiq/file/{f}", AdditionalPayload = new() { ["text"] = "route only" } };
        var fromId = new UniversalSearchDocument { Id = $"WorkIqFile/{f:N}/0", Name = "Plan.docx", AdditionalPayload = new() { ["text"] = "id only" } };
        var wiki = new UniversalSearchDocument { Name = "Runbook", Route = "/workiq/wiki/page/42", AdditionalPayload = new() { ["text"] = "wiki" } };
        var json = new UniversalSearchDocument { Name = "J.docx", AdditionalPayload = new() { ["workiq_file_id"] = System.Text.Json.JsonSerializer.SerializeToElement(f.ToString()), ["text"] = "x" } };
        var unknown = new UniversalSearchDocument { Name = "Mystery", AdditionalPayload = new() { ["text"] = "who knows" } };

        DeepResearchDocuments.Origin(fromRoute).Should().Be($"file:{f}");
        DeepResearchDocuments.Origin(fromId).Should().Be($"file:{f}");
        DeepResearchDocuments.Origin(json).Should().Be($"file:{f}");
        DeepResearchDocuments.Origin(wiki).Should().Be("wiki:42");
        DeepResearchDocuments.Origin(unknown).Should().BeNull();

        var picked = DeepResearchDocuments.Pick(new[] { unknown, wiki, fromRoute }, "q", new HashSet<Guid>());
        picked.Select(p => p.SourceId).Should().Equal("wiki:42", $"file:{f}");
    }

    [Fact]
    public async Task ThePickedPassagesStillGoThroughThePerPassageAccessCheck()
    {
        var mine = Guid.NewGuid();
        var notMine = Guid.NewGuid();
        var hits = new[] { Chunk(notMine, "Secret.docx", 0, "secret"), Chunk(mine, "Mine.docx", 0, "mine") };
        var step = new ResearchStep { Title = "Docs", Question = "What do my notes say?", Source = new ResearchSource { Kind = ResearchSource.Files, Name = "x" } };

        var allowed = await DeepResearchSources.FilesAsync(step, 2,
            q => Task.FromResult(DeepResearchDocuments.Pick(hits, q, new HashSet<Guid>())),
            _ => Task.FromResult(new List<ResearchPassage>()),
            p => DeepResearchPassageAccess.CanSeeAsync(p, null, f => Task.FromResult(f == mine), _ => Task.FromResult(false), _ => Task.FromResult(false)));

        allowed.Should().ContainSingle();
        allowed[0].Name.Should().Be("Mine.docx");
        allowed[0].Id.Should().Be("S2.1");
    }

    [Theory]
    [InlineData("What does Fleet review 2026.docx say?", "Fleet review 2026.docx", true)]
    [InlineData("per the 'fleet review 2026' document", "Fleet_review-2026.pdf", true)]
    [InlineData("Why did delays rise?", "Fleet review 2026.docx", false)]
    [InlineData("the planning cycle", "Plan.docx", false)] // a word inside another word is not a name
    [InlineData("see Q3.xlsx", "Q3.xlsx", true)]
    public void NamesMatchWholeFileNames(string text, string file, bool expected) =>
        DeepResearchDocuments.Names(text, file).Should().Be(expected);

    [Fact]
    public void ASavedReportIsMarkedInTheFileAndRecognisedWhenIndexed()
    {
        var report = DeepResearchDocuments.MarkAsReport(AgentOfficeFiles.Docx("Why appearances fell", "# Why appearances fell\n\nText.", "PulseIQ"));
        DeepResearchDocuments.IsReportFile("Why appearances fell.docx", new MemoryStream(report)).Should().BeTrue();

        var ordinary = AgentOfficeFiles.Docx("My notes", "# My notes\n\nText.", "PulseIQ");
        DeepResearchDocuments.IsReportFile("My notes.docx", new MemoryStream(ordinary)).Should().BeFalse();
        DeepResearchDocuments.IsReportFile("notes.pdf", new MemoryStream(report)).Should().BeFalse();
        DeepResearchDocuments.IsReportFile("broken.docx", new MemoryStream(new byte[] { 1, 2, 3 })).Should().BeFalse();
        // the marked report is still a readable Word document
        ValuePulse.Backend.API.Services.WorkIq.WorkIqIndexer.Extract("r.docx", new MemoryStream(report)).Should().Contain("Text.");
    }
}
