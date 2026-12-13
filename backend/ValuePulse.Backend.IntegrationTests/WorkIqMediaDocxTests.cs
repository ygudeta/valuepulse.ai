using System;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml.Packaging;
using FluentAssertions;
using ValuePulse.Backend.API.Service;
using Xunit;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>A17: the Word export of a document with an embedded video keeps a poster image and a link, named after the file, to the viewer.</summary>
    public class WorkIqMediaDocxTests
    {
        // a 1x1 PNG
        private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

        private static byte[] Export(WorkVisual media) => WorkFiles.Docx(new WorkDoc
        {
            Kind = "document", Format = "docx", Title = "factory-test PRD", Date = "2026-01-01",
            Sections = { new WorkSection { Heading = "Recording", Markdown = "The journey, recorded.", Visuals = { media } } },
        }, plain: true);

        [Fact]
        public void A_video_exports_a_poster_image_and_a_hyperlink_named_after_the_file()
        {
            var url = "https://app.example/workiq/file/3f2b1c9e-0000-4000-8000-000000000001";
            var bytes = Export(new WorkVisual { Kind = "media", MediaName = "factory-test-journey.mp4", MediaUrl = url, Poster = Png });
            using var ms = new MemoryStream(bytes);
            using var doc = WordprocessingDocument.Open(ms, false);
            var main = doc.MainDocumentPart!;

            main.ImageParts.Should().NotBeEmpty("the poster picture is in the .docx");
            main.Document.Body!.Descendants<DocumentFormat.OpenXml.Drawing.Wordprocessing.Inline>().Should().NotBeEmpty();

            var link = main.Document.Body!.Descendants<W.Hyperlink>().Single(h => h.InnerText == "Watch: factory-test-journey.mp4");
            main.HyperlinkRelationships.Single(r => r.Id == link.Id!.Value).Uri.ToString().Should().Be(url);
        }

        [Fact]
        public void Audio_has_no_poster_but_keeps_the_link()
        {
            var url = "https://app.example/workiq/file/3f2b1c9e-0000-4000-8000-000000000002";
            using var ms = new MemoryStream(Export(new WorkVisual { Kind = "media", MediaName = "factory-test-voice.mp3", MediaUrl = url }));
            using var doc = WordprocessingDocument.Open(ms, false);
            var main = doc.MainDocumentPart!;
            main.ImageParts.Where(p => p.ContentType == "image/png" && main.Document.Body!.InnerXml.Contains(main.GetIdOfPart(p))).Should().BeEmpty();
            main.Document.Body!.Descendants<W.Hyperlink>().Should().ContainSingle(h => h.InnerText == "Watch: factory-test-voice.mp3");
        }

        [Fact]
        public void A_media_visual_without_a_valid_link_is_dropped_and_a_bad_poster_does_not_break_the_export()
        {
            var doc = new WorkDoc { Kind = "document", Sections = { new WorkSection { Visuals = { new WorkVisual { Kind = "media", MediaName = "x.mp4", MediaUrl = "not a url" } } } } };
            WorkFiles.ResolveVisuals(doc, new());
            doc.Sections[0].Visuals.Should().BeEmpty();
            var bytes = Export(new WorkVisual { Kind = "media", MediaName = "x.mp4", MediaUrl = "https://app.example/workiq/file/1", Poster = "!!not base64!!" });
            bytes.Length.Should().BeGreaterThan(1000);
        }
    }
}
