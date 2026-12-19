using FluentAssertions;
using Hangfire;
using Hangfire.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.Connectors.SourceCatalog;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A14: deleting a connection leaves nothing of its catalog details behind: no scheduled catalog-details job and no
/// SourceDetails (owner and grantee names), SourceDetailAccepts, SourceSyncSettings or SourceSyncRuns rows. Another
/// connection's rows, and another company's, stay. Runs the real DELETE /connections action on an in-memory database.
/// </summary>
public class SourceCatalogConnectionDeleteTests
{
    private const long Company = 1, OtherCompany = 2;
    private const long Deleted = 5, Kept = 6, OtherCompanyConn = 7;

    private sealed class FakeUser : ICurrentUserContext
    {
        public long UserId { get; init; } = 10;
        public long CompanyId { get; init; } = Company;
        public long RoleId { get; init; } = 1;
    }

    /// <summary>Remembers the recurring jobs registered and removed, like Hangfire's store would.</summary>
    private sealed class FakeJobs : IRecurringJobManager
    {
        public readonly HashSet<string> Jobs = new();
        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options) => Jobs.Add(recurringJobId);
        public void Trigger(string recurringJobId) { }
        public void RemoveIfExists(string recurringJobId) => Jobs.Remove(recurringJobId);
    }

    private sealed class Targets : ICatalogTargets
    {
        public Task<List<TargetTable>> LoadAsync(long connectionId, CancellationToken ct) =>
            Task.FromResult(new List<TargetTable> { new($"t{connectionId}", "sales", "orders", null, new(), null) });
        public Task SetTableSourceNoteAsync(string tableKey, string? note, CancellationToken ct) => Task.CompletedTask;
        public Task SetTableDescriptionAsync(string tableKey, string text, CancellationToken ct) => Task.CompletedTask;
        public Task SetColumnDescriptionAsync(string columnKey, string text, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class Readers : ISourceCatalogReaderFactory
    {
        private sealed class R : ISourceCatalogReader
        {
            public string Platform => "Databricks";
            public Task<SourceReadResult> ReadAsync(CancellationToken ct)
            {
                var r = new SourceReadResult();
                r.Items.Add(new SourceItem("sales", "orders", null, SourceKind.Description, "description", "factory-test orders"));
                r.Items.Add(new SourceItem("sales", "orders", null, SourceKind.Tag, "pii", "no"));
                r.Items.Add(new SourceItem("sales", "orders", null, SourceKind.Owner, "owner", "factory-test owner person"));
                r.Items.Add(new SourceItem("sales", "orders", null, SourceKind.Grant, "factory-test grantee", "SELECT"));
                return Task.FromResult(r);
            }
        }
        public (ISourceCatalogReader Reader, ReadOnlySql? Guard)? Create(ConnectionDB c) => (new R(), null);
    }

    private static ConnectionDB Conn(long id, long company) => new()
    {
        Id = id, CompanyId = company, Name = $"dbx {id}", PlatformName = "databricks", Type = "databricks", Status = "active", Note = "",
        Auth = new(), Resource = new ResourceDetailPost { Catalog = "main" },
    };

    private static async Task SyncAndSchedule(AppDbContext db, FakeJobs jobs, long company, long connectionId)
    {
        var svc = new SourceCatalogSyncService(db, new Targets(), new Readers(), NullLogger<SourceCatalogSyncService>.Instance);
        (await svc.SyncAsync(company, connectionId, "manual", 10, CancellationToken.None)).Should().NotBeNull();
        var detail = await db.SourceDetails.FirstAsync(d => d.ConnectionId == connectionId && d.Kind == "description");
        db.SourceDetailAccepts.Add(new SourceDetailAcceptDb { CompanyId = company, DetailId = detail.Id, TableKey = detail.TableKey, PreviousText = "ours", AcceptedText = detail.Value, ById = 10 });
        db.SourceSyncSettings.Add(new SourceSyncSettingDb { CompanyId = company, ConnectionId = connectionId, Frequency = "daily", UpdatedById = 10 });
        await db.SaveChangesAsync();
        jobs.AddOrUpdate(SourceCatalogSyncService.JobId(connectionId), Job.FromExpression(() => Console.WriteLine()), "0 3 * * *", new RecurringJobOptions());
    }

    [Fact]
    public async Task Deleting_a_connection_removes_its_catalog_details_job_and_rows_and_keeps_everyone_elses()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("source-delete-" + Guid.NewGuid()).Options);
        db.Connections.AddRange(Conn(Deleted, Company), Conn(Kept, Company), Conn(OtherCompanyConn, OtherCompany));
        await db.SaveChangesAsync();
        var jobs = new FakeJobs();
        await SyncAndSchedule(db, jobs, Company, Deleted);
        await SyncAndSchedule(db, jobs, Company, Kept);
        await SyncAndSchedule(db, jobs, OtherCompany, OtherCompanyConn);
        (await db.SourceDetails.CountAsync(d => d.ConnectionId == Deleted && (d.Kind == "owner" || d.Kind == "grant"))).Should().Be(2);

        var controller = new ConnectionsController(db, null!, null!, null!, jobs, NullLogger<ConnectionsController>.Instance, new FakeUser(), null!, null!, null!, null!);
        var result = await controller.Delete(new ConnectionDeletePayload { Connections = new List<long> { Deleted } });
        result.Should().BeOfType<NoContentResult>();

        db.ChangeTracker.Clear();
        (await db.Connections.AnyAsync(c => c.Id == Deleted)).Should().BeFalse();
        (await db.SourceDetails.CountAsync(d => d.ConnectionId == Deleted)).Should().Be(0);
        (await db.SourceSyncSettings.CountAsync(s => s.ConnectionId == Deleted)).Should().Be(0);
        (await db.SourceSyncRuns.CountAsync(r => r.ConnectionId == Deleted)).Should().Be(0);
        var keptDetailIds = await db.SourceDetails.Select(d => d.Id).ToListAsync();
        (await db.SourceDetailAccepts.CountAsync(a => !keptDetailIds.Contains(a.DetailId))).Should().Be(0, "the deleted connection's accept history goes too");
        jobs.Jobs.Should().NotContain(SourceCatalogSyncService.JobId(Deleted));

        foreach (var (conn, company) in new[] { (Kept, Company), (OtherCompanyConn, OtherCompany) })
        {
            (await db.SourceDetails.CountAsync(d => d.ConnectionId == conn && d.CompanyId == company)).Should().Be(4);
            (await db.SourceSyncSettings.CountAsync(s => s.ConnectionId == conn)).Should().Be(1);
            (await db.SourceSyncRuns.CountAsync(r => r.ConnectionId == conn)).Should().Be(1);
            var ids = await db.SourceDetails.Where(d => d.ConnectionId == conn).Select(d => d.Id).ToListAsync();
            (await db.SourceDetailAccepts.CountAsync(a => ids.Contains(a.DetailId))).Should().Be(1);
            jobs.Jobs.Should().Contain(SourceCatalogSyncService.JobId(conn));
        }
    }

    [Fact]
    public async Task Deleting_another_companys_connection_id_touches_nothing()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("source-delete-" + Guid.NewGuid()).Options);
        db.Connections.Add(Conn(OtherCompanyConn, OtherCompany));
        await db.SaveChangesAsync();
        var jobs = new FakeJobs();
        await SyncAndSchedule(db, jobs, OtherCompany, OtherCompanyConn);

        var controller = new ConnectionsController(db, null!, null!, null!, jobs, NullLogger<ConnectionsController>.Instance, new FakeUser(), null!, null!, null!, null!);
        (await controller.Delete(new ConnectionDeletePayload { Connections = new List<long> { OtherCompanyConn } })).Should().BeOfType<NotFoundObjectResult>();

        (await db.SourceDetails.CountAsync()).Should().Be(4);
        (await db.SourceSyncRuns.CountAsync()).Should().Be(1);
        (await db.SourceSyncSettings.CountAsync()).Should().Be(1);
        (await db.SourceDetailAccepts.CountAsync()).Should().Be(1);
        jobs.Jobs.Should().Contain(SourceCatalogSyncService.JobId(OtherCompanyConn));
    }

    [Fact]
    public async Task Forget_is_scoped_to_the_company_even_when_ids_collide()
    {
        // a row filed under another company with the same connection id (should never happen, but must not be reachable)
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("source-delete-" + Guid.NewGuid()).Options);
        db.SourceDetails.Add(new SourceDetailDb { CompanyId = OtherCompany, ConnectionId = Deleted, Kind = "owner", Name = "owner", Value = "someone" });
        db.SourceSyncRuns.Add(new SourceSyncRunDb { CompanyId = OtherCompany, ConnectionId = Deleted });
        db.SourceSyncSettings.Add(new SourceSyncSettingDb { CompanyId = OtherCompany, ConnectionId = Deleted });
        await db.SaveChangesAsync();

        await SourceCatalogSyncService.ForgetConnectionsAsync(db, new FakeJobs(), Company, new List<long> { Deleted });
        await db.SaveChangesAsync();

        (await db.SourceDetails.CountAsync()).Should().Be(1);
        (await db.SourceSyncRuns.CountAsync()).Should().Be(1);
        (await db.SourceSyncSettings.CountAsync()).Should().Be(1);
    }
}
