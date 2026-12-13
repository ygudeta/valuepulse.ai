using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using FluentAssertions;
using ValuePulse.Backend.API.Services.WorkIq;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>A13/A14: the caption typed at Insert &gt; Video or audio is saved in the document's link text and read back with the embed.</summary>
    public class WorkIqDocumentMediaCaptionTests
    {
        private static byte[] Docx(params (Guid Id, string Text)[] links)
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                void Put(string name, string xml) { using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); w.Write(xml); }
                var body = new StringBuilder();
                var rels = new StringBuilder();
                for (var i = 0; i < links.Length; i++)
                {
                    body.Append($"<w:p><w:hyperlink r:id=\"rId{10 + i}\"><w:r><w:t>{links[i].Text}</w:t></w:r></w:hyperlink></w:p>");
                    rels.Append($"<Relationship Id=\"rId{10 + i}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink\" Target=\"https://app.example/workiq/file/{links[i].Id}\" TargetMode=\"External\"/>");
                }
                Put("word/document.xml", $"<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><w:body>{body}</w:body></w:document>");
                Put("word/_rels/document.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{rels}</Relationships>");
            }
            return ms.ToArray();
        }

        [Fact]
        public void A_caption_after_the_dash_in_the_link_text_is_read_back_and_a_plain_link_has_none()
        {
            var a = Guid.NewGuid(); var b = Guid.NewGuid();
            var caps = WorkIqService.LinkCaptions(Docx((a, "Watch: journey.mp4 — Release walkthrough"), (b, "Watch: voice.wav")));
            caps.Should().ContainKey(a).WhoseValue.Should().Be("Release walkthrough");
            caps.Should().NotContainKey(b);
        }

        [Fact]
        public void Bytes_that_are_not_a_Word_file_have_no_captions() => WorkIqService.LinkCaptions(new byte[] { 1, 2 }).Should().BeEmpty();
    }
}
