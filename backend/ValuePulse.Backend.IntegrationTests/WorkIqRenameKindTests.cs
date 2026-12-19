using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>S12192: renaming a file gives it the Kind and ContentType of its new extension (what the editor choice and the download use).</summary>
    public class WorkIqRenameKindTests
    {
        private const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

        private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        private static WorkIqService Svc(AppDbContext db) =>
            new(db, null!, null!, new WorkIqIndexer(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<WorkIqIndexer>.Instance));

        private static Guid Add(AppDbContext db, string name, string kind, string? contentType, long owner = 1)
        {
            var id = Guid.NewGuid();
            db.WorkIqFiles.Add(new WorkIqFileDb
            {
                Id = id, CompanyId = 1, OwnerUserId = owner, Name = name, Kind = kind, ContentType = contentType,
                StorageKey = kind == "folder" ? null : "k", StorageProvider = "local", Version = 1,
            });
            db.SaveChanges();
            return id;
        }

        private static Task<WorkIqFileDto> Rename(WorkIqService s, Guid id, string name, long user = 1) =>
            s.UpdateAsync(1, user, id, name, null, null, false, null, CancellationToken.None);

        private static WorkIqFileDb Row(AppDbContext db, Guid id) => db.WorkIqFiles.AsNoTracking().First(x => x.Id == id);

        [Fact] // A1, A2
        public async Task Renaming_a_file_without_extension_to_docx_makes_it_a_document_with_the_docx_content_type()
        {
            var db = Db(); var s = Svc(db);
            var id = Add(db, "factory-test x", "other", "application/octet-stream");

            var dto = await Rename(s, id, "factory-test x.docx");

            dto.Kind.Should().Be("document");
            Row(db, id).Kind.Should().Be("document");
            Row(db, id).ContentType.Should().Be(Docx);
        }

        [Fact] // A4 (type part)
        public async Task Renaming_to_mp4_gives_video_content_type()
        {
            var db = Db(); var s = Svc(db);
            var id = Add(db, "factory-test clip", "other", "application/octet-stream");
            await Rename(s, id, "factory-test clip.mp4");
            Row(db, id).ContentType.Should().Be("video/mp4");
            Row(db, id).Kind.Should().Be("other");
        }

        [Fact] // A5
        public async Task Unknown_extension_gives_other_and_no_extension_keeps_the_old_one()
        {
            var db = Db(); var s = Svc(db);
            var id = Add(db, "factory-test x.docx", "document", Docx);

            await Rename(s, id, "factory-test x");
            Row(db, id).Name.Should().Be("factory-test x.docx");
            Row(db, id).Kind.Should().Be("document");
            Row(db, id).ContentType.Should().Be(Docx);

            await Rename(s, id, "factory-test x.unknownext");
            Row(db, id).Kind.Should().Be("other");
            Row(db, id).ContentType.Should().Be(WorkIqService.ContentTypeOf("factory-test x.unknownext"));
        }

        [Fact] // A6
        public async Task Drawings_and_folders_keep_their_kind_and_content_type_on_rename()
        {
            var db = Db(); var s = Svc(db);
            var drawing = Add(db, "factory-test d" + WorkIqDrawingFile.Extension, WorkIqDrawingFile.Kind, "application/vnd.excalidraw+json");
            var folder = Add(db, "factory-test F", "folder", null);

            await Rename(s, drawing, "factory-test d.docx");
            Row(db, drawing).Kind.Should().Be(WorkIqDrawingFile.Kind);
            Row(db, drawing).ContentType.Should().Be("application/vnd.excalidraw+json");

            await Rename(s, folder, "factory-test F.docx");
            Row(db, folder).Kind.Should().Be("folder");
            Row(db, folder).ContentType.Should().BeNull();
        }

        [Fact] // A7
        public async Task Starring_leaves_the_type_and_a_non_editor_cannot_rename()
        {
            var db = Db(); var s = Svc(db);
            var id = Add(db, "factory-test x", "other", "application/octet-stream");

            await s.UpdateAsync(1, 1, id, null, true, null, false, null, CancellationToken.None);
            Row(db, id).Kind.Should().Be("other");
            Row(db, id).ContentType.Should().Be("application/octet-stream");

            var act = () => Rename(s, id, "factory-test x.docx", user: 2);
            (await act.Should().ThrowAsync<WorkIqException>()).Which.Status.Should().BeOneOf(403, 404);
            Row(db, id).Name.Should().Be("factory-test x");
            Row(db, id).Kind.Should().Be("other");
        }
    }
}
