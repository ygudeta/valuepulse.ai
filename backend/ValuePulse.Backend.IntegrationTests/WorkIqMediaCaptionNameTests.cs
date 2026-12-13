using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using FluentAssertions;
using ValuePulse.Backend.API.Services.WorkIq;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>A file name may hold " — " itself: none of it is read as the caption.</summary>
    public class WorkIqMediaCaptionNameTests
    {
        private static byte[] Docx(Guid id, string text)
        {
            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                void Put(string name, string xml) { using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false)); w.Write(xml); }
                Put("word/document.xml", $"<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><w:body><w:p><w:hyperlink r:id=\"rId1\"><w:r><w:t>{text}</w:t></w:r></w:hyperlink></w:p></w:body></w:document>");
                Put("word/_rels/document.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink\" Target=\"https://app.example/workiq/file/{id}\" TargetMode=\"External\"/></Relationships>");
            }
            return ms.ToArray();
        }

        [Theory]
        [InlineData("Watch: Q3 — demo.mp4", null)]
        [InlineData("Watch: Q3 — demo.mp4 — Release walkthrough", "Release walkthrough")]
        public void The_caption_starts_after_the_file_name(string text, string? caption)
        {
            var id = Guid.NewGuid();
            var caps = WorkIqService.LinkCaptions(Docx(id, text), new Dictionary<Guid, string> { [id] = "Q3 — demo.mp4" });
            caps.GetValueOrDefault(id).Should().Be(caption);
        }
    }
}
