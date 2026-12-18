using System.IO;
using System.Linq;
using DocumentFormat.OpenXml.Packaging;
using FluentAssertions;
using ValuePulse.Backend.API.Service;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>A media link in a Word export is only ever a web link to a WorkIQ file page.</summary>
    public class WorkIqMediaLinkSchemeTests
    {
        private static WorkDoc Doc(string url) => new()
        {
            Kind = "document", Format = "docx", Title = "factory-test", Date = "2026-01-01",
            Sections = { new WorkSection { Heading = "Recording", Markdown = "x", Visuals = { new WorkVisual { Kind = "media", MediaName = "factory-test.mp4", MediaUrl = url } } } },
        };

        [Theory]
        [InlineData("javascript:alert(1)//workiq/file/1")]
        [InlineData("javascript:/workiq/file/1")]
        [InlineData("file:///workiq/file/1")]
        [InlineData("data:text/html,/workiq/file/1")]
        [InlineData("https://app.example/other/page")]
        public void Any_other_link_is_never_made_clickable(string url)
        {
            using var ms = new MemoryStream(WorkFiles.Docx(Doc(url), plain: true));
            using var docx = WordprocessingDocument.Open(ms, false);
            docx.MainDocumentPart!.HyperlinkRelationships.Should().BeEmpty();

            var doc = Doc(url);
            WorkFiles.ResolveVisuals(doc, new());
            doc.Sections[0].Visuals.Should().BeEmpty();
        }

        [Theory]
        [InlineData("https://app.example/workiq/file/3f2b1c9e-0000-4000-8000-000000000001")]
        [InlineData("http://localhost:7900/workiq/file/3f2b1c9e-0000-4000-8000-000000000001")]
        public void A_WorkIQ_file_page_stays_a_link(string url)
        {
            using var ms = new MemoryStream(WorkFiles.Docx(Doc(url), plain: true));
            using var docx = WordprocessingDocument.Open(ms, false);
            docx.MainDocumentPart!.HyperlinkRelationships.Single().Uri.ToString().Should().Be(url);
        }
    }
}
