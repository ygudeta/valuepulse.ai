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
    /// <summary>S12191: restoring a file whose folder is still in the trash must not make it vanish.</summary>
    public class WorkIqRestoreFromTrashedFolderTests
    {
        private static AppDbContext Db() => new(new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        private static WorkIqService Svc(AppDbContext db) =>
            new(db, null!, null!, new WorkIqIndexer(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<WorkIqIndexer>.Instance));

        private static Guid Add(AppDbContext db, string name, string kind, Guid? parent = null, bool trashed = false)
        {
            var id = Guid.NewGuid();
            db.WorkIqFiles.Add(new WorkIqFileDb
            {
                Id = id, CompanyId = 1, OwnerUserId = 1, Name = name, Kind = kind, ParentId = parent, StorageKey = "k", StorageProvider = "local", Version = 1,
                TrashedAt = trashed ? DateTime.UtcNow : null,
            });
            db.SaveChanges();
            return id;
        }

        private static Task<WorkIqFileDto> Patch(WorkIqService s, Guid id, bool trashed, long user = 1) =>
            s.UpdateAsync(1, user, id, null, null, trashed, false, null, CancellationToken.None);

        private static async Task<string[]> Listed(WorkIqService s, Guid? folder = null) =>
            (await s.ListAsync(1, 1, "files", folder, null, CancellationToken.None)).Select(x => x.Name).ToArray();

        [Fact] // A3
        public async Task A_file_restored_while_its_folder_is_still_trashed_lands_in_My_files_and_says_so()
        {
            var db = Db(); var s = Svc(db);
            var folder = Add(db, "factory-test F", "folder");
            var file = Add(db, "factory-test A.docx", "document", folder);
            await Patch(s, file, true);
            await Patch(s, folder, true);

            var restored = await Patch(s, file, false);

            restored.ParentId.Should().BeNull();
            restored.Notice.Should().Contain("My files").And.Contain("folder is still in the trash");
            (await Listed(s)).Should().Contain("factory-test A.docx");
            (await s.ListAsync(1, 1, "trash", null, null, CancellationToken.None)).Select(x => x.Name).Should().Equal("factory-test F");
        }

        [Fact] // A4
        public async Task A_file_restored_while_its_folder_is_not_trashed_keeps_its_folder()
        {
            var db = Db(); var s = Svc(db);
            var folder = Add(db, "factory-test F", "folder");
            var file = Add(db, "factory-test A.docx", "document", folder);
            await Patch(s, file, true);

            var restored = await Patch(s, file, false);

            restored.ParentId.Should().Be(folder);
            restored.Notice.Should().BeNull();
            (await Listed(s, folder)).Should().Contain("factory-test A.docx");
        }

        [Fact] // A5
        public async Task A_folder_restored_under_a_trashed_folder_keeps_its_parent()
        {
            var db = Db(); var s = Svc(db);
            var f = Add(db, "factory-test F", "folder");
            var g = Add(db, "factory-test G", "folder", f);
            await Patch(s, g, true);
            await Patch(s, f, true);

            var restoredG = await Patch(s, g, false);
            restoredG.ParentId.Should().Be(f);
            restoredG.Notice.Should().BeNull();

            await Patch(s, f, false);
            (await Listed(s)).Should().Contain("factory-test F");
            (await Listed(s, f)).Should().Contain("factory-test G");
        }

        [Fact] // A6
        public async Task Restoring_the_folder_later_leaves_the_file_in_My_files_and_a_non_owner_cannot_restore()
        {
            var db = Db(); var s = Svc(db);
            var folder = Add(db, "factory-test F", "folder");
            var file = Add(db, "factory-test A.docx", "document", folder);
            await Patch(s, file, true);
            await Patch(s, folder, true);
            await Patch(s, file, false);
            await Patch(s, folder, false);

            (await Listed(s)).Count(n => n == "factory-test A.docx").Should().Be(1);
            (await Listed(s, folder)).Should().NotContain("factory-test A.docx");

            await Patch(s, file, true);
            var act = () => Patch(s, file, false, user: 2);
            (await act.Should().ThrowAsync<WorkIqException>()).Which.Status.Should().BeOneOf(403, 404);
        }
    }
}
