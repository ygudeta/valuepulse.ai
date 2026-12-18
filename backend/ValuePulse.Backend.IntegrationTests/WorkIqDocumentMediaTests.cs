using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>A13-A16, A19: media in a document is a link kept in the document itself; who may play it is decided per person by the real access check.</summary>
    public class WorkIqDocumentMediaTests
    {
        private static byte[] Docx(params string[] urls) => WorkFiles.Docx(new WorkDoc
        {
            Kind = "document", Format = "docx", Title = "factory-test PRD", Date = "2026-01-01",
            Sections = { new WorkSection { Heading = "Recording", Markdown = "x", Visuals = urls.Select(u => new WorkVisual { Kind = "media", MediaName = "m", MediaUrl = u }).ToList() } },
        }, plain: true);

        private static string Url(Guid id) => $"https://app.example/workiq/file/{id}";

        /// <summary>The real WorkIqService (real access check) over an in-memory database; reading the document itself returns fixed bytes.</summary>
        private sealed class Svc : WorkIqService
        {
            private readonly byte[] _doc;
            public Svc(AppDbContext db, byte[] doc) : base(db, null!, null!, null!) { _doc = doc; }
            public override Task<(Stream Content, string Name, string ContentType)> ReadAsync(long companyId, long userId, Guid id, CancellationToken ct, bool markOpened = true) =>
                Task.FromResult<(Stream, string, string)>((new MemoryStream(_doc), "factory-test-prd.docx", "application/octet-stream"));
        }

        private static AppDbContext Db() => new(new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        private static Guid Add(AppDbContext db, string name, long owner = 1, bool trashed = false)
        {
            var id = Guid.NewGuid();
            db.WorkIqFiles.Add(new WorkIqFileDb { Id = id, CompanyId = 1, OwnerUserId = owner, Name = name, Kind = "other", StorageKey = "k", StorageProvider = "local", Version = 1, TrashedAt = trashed ? DateTime.UtcNow : null });
            db.SaveChanges();
            return id;
        }

        [Fact]
        public void The_links_in_a_document_are_what_makes_a_media_embed_and_are_kept_in_order_without_repeats()
        {
            var a = Guid.NewGuid(); var b = Guid.NewGuid();
            WorkIqService.LinkedFiles(Docx(Url(a), Url(b), Url(a))).Should().Equal(a, b);
        }

        [Fact]
        public void Bytes_that_are_not_a_Word_file_hold_no_media() => WorkIqService.LinkedFiles(new byte[] { 1, 2, 3 }).Should().BeEmpty();

        [Fact] // A13, A14, A15: the player list comes from the saved document, so it is the same after a reload
        public async Task The_owner_gets_a_player_entry_for_each_video_and_audio_file_and_nothing_for_other_links()
        {
            var db = Db();
            var video = Add(db, "factory-test-journey.mp4"); var audio = Add(db, "factory-test-voice.mp3"); var other = Add(db, "notes.docx"); var gif = Add(db, "factory-test-journey.gif");
            var list = await new Svc(db, Docx(Url(video), Url(audio), Url(other), Url(gif), Url(Guid.NewGuid()))).MediaInDocumentAsync(1, 1, Guid.NewGuid(), CancellationToken.None);
            list.Select(x => (x.Id, x.Kind, x.Access, x.Name)).Should().Equal((video, "video", true, "factory-test-journey.mp4"), (audio, "audio", true, "factory-test-voice.mp3"));
        }

        [Fact] // A16: user 13 can open the document but has no share on the video: a placeholder, with no name, from the real access check
        public async Task A_person_without_access_to_the_media_gets_a_placeholder_entry_with_no_name()
        {
            var db = Db();
            var video = Add(db, "factory-test-secret-plan.mp4");
            var list = await new Svc(db, Docx(Url(video))).MediaInDocumentAsync(1, 13, Guid.NewGuid(), CancellationToken.None);
            list.Should().ContainSingle();
            list[0].Access.Should().BeFalse();
            list[0].Name.Should().BeNull();
            list[0].Kind.Should().Be("video");
        }

        [Fact] // A16: a file in the trash is only its owner's
        public async Task A_trashed_video_is_a_placeholder_for_everyone_but_its_owner()
        {
            var db = Db();
            var video = Add(db, "factory-test-old.mp4", owner: 1, trashed: true);
            (await new Svc(db, Docx(Url(video))).MediaInDocumentAsync(1, 1, Guid.NewGuid(), CancellationToken.None)).Single().Access.Should().BeTrue();
            (await new Svc(db, Docx(Url(video))).MediaInDocumentAsync(1, 13, Guid.NewGuid(), CancellationToken.None)).Single().Access.Should().BeFalse();
        }
    }
}
