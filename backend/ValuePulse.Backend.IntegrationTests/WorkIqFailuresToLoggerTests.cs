using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.IntegrationTests;

/// <summary>
/// S01011: WorkIQ failures (team lookup, in-file comments, access request) go to the app logger as Warnings with ids as
/// fields and the exception attached, not to Console.Error; the fallbacks are unchanged and nothing secret is logged.
/// </summary>
[Collection("WorkIqConsole")]
public sealed class WorkIqFailuresToLoggerTests : IDisposable
{
    private const string Marker = "factory-test-marker-s01011";
    private readonly TextWriter _oldError = Console.Error;
    private readonly StringWriter _stderr = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vp-s01011-" + Guid.NewGuid().ToString("N"));

    public WorkIqFailuresToLoggerTests() => Console.SetError(_stderr);

    public void Dispose()
    {
        Console.SetError(_oldError);
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    // ---- helpers ----

    public sealed record Entry(string Category, LogLevel Level, string Message, Exception? Exception, Dictionary<string, string> Fields);

    private sealed class Sink { public ConcurrentQueue<Entry> Entries { get; } = new(); }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        private readonly Sink _sink;
        public CapturingLogger(Sink sink) => _sink = sink;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var fields = new Dictionary<string, string>();
            if (state is IEnumerable<KeyValuePair<string, object?>> kv)
                foreach (var p in kv) fields[p.Key] = p.Value?.ToString() ?? "";
            _sink.Entries.Enqueue(new Entry(typeof(T).Name, logLevel, formatter(state, exception), exception, fields));
        }
    }

    private sealed class FakeArango : ArangoGraphService
    {
        public FakeArango() : base("http://127.0.0.1:1", "db", "u", "p", NullLogger<ArangoGraphService>.Instance) { }
        public override Task CreateCollectionAsync(string collectionName) => Task.CompletedTask;
        public override Task<List<T>> QueryAsync<T>(string aql, Dictionary<string, object> bindVars)
        {
            var co = (long)bindVars["co"];
            // the second team has no member list, so reading the person's teams throws
            var teams = new List<AccessTeamDoc>
            {
                new() { Key = AccessTeamService.EveryoneKey(co), CompanyId = co, Everyone = true, Name = "Everyone" },
                new() { Key = "factory-test-broken", CompanyId = co, Name = "factory-test broken", ParentKey = AccessTeamService.EveryoneKey(co), Members = null! },
            };
            return Task.FromResult((List<T>)(object)teams);
        }
    }

    private sealed class Env : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class Me : ICurrentUserContext
    {
        public Me(long company, long user) { CompanyId = company; UserId = user; }
        public long CompanyId { get; }
        public long UserId { get; }
        public long RoleId => 0;
    }

    private IConfiguration Config() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["WorkIq:LocalRoot"] = _root, ["Collab:AppUrl"] = "https://app.example.test",
    }).Build();

    private static AppDbContext NewDb(string? name = null) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name ?? Guid.NewGuid().ToString()).Options);

    private static void Person(AppDbContext db, long company, long id, string name) =>
        db.Users.Add(new() { Id = id, CompanyId = company, Name = name, Email = $"u{id}@example.test", Status = "active" });

    private void NothingOnConsole()
    {
        var text = _stderr.ToString();
        text.Should().NotContain("WorkIQ:");
        text.Should().NotContain(Marker);
    }

    private static void NoMarkerInLogs(Sink sink) =>
        sink.Entries.Should().OnlyContain(e => !e.Message.Contains(Marker) && !(e.Exception != null && e.Exception.Message.Contains(Marker)) && !e.Fields.Values.Any(v => v.Contains(Marker)));

    // ---- A1, A2, A6: team lookup ----

    [Fact]
    public async Task Team_lookup_failure_is_a_warning_and_access_is_not_widened()
    {
        const long company = 770101, owner = 10, friend = 11;
        var sink = new Sink();
        var db = NewDb();
        Person(db, company, owner, "Olive Owner"); Person(db, company, friend, "Fred Friend");
        var file = new WorkIqFileDb
        {
            Id = Guid.NewGuid(), CompanyId = company, OwnerUserId = owner, Name = $"{Marker}.docx", Kind = "document",
            StorageKey = "x", StorageProvider = "local", Version = 1,
        };
        db.WorkIqFiles.Add(file);
        db.WorkIqShares.Add(new WorkIqShareDb { Id = Guid.NewGuid(), CompanyId = company, FileId = file.Id, UserId = 0, TeamKey = AccessTeamService.EveryoneKey(company), Role = "viewer" });
        await db.SaveChangesAsync();
        var services = new ServiceCollection()
            .AddSingleton(new AccessTeamService(new FakeArango(), NullLogger<AccessTeamService>.Instance))
            .AddSingleton<ILogger<WorkIqService>>(new CapturingLogger<WorkIqService>(sink)).BuildServiceProvider();
        var indexer = new WorkIqIndexer(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WorkIqIndexer>.Instance);
        var svc = new WorkIqService(db, Config(), new Env(), indexer, services);

        var keys = await svc.TeamKeysAsync(company, friend);

        keys.Should().BeEmpty("a failed lookup never widens access");
        var w = sink.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning && e.Category == nameof(WorkIqService)).Subject;
        w.Exception.Should().NotBeNull("the exception is passed as the exception argument");
        w.Fields.Should().ContainKey("UserId").WhoseValue.Should().Be(friend.ToString());
        w.Fields.Should().ContainKey("CompanyId").WhoseValue.Should().Be(company.ToString());
        w.Message.Should().NotContain(w.Exception!.Message, "the exception is not interpolated into the text");

        // a file shared only with a team the person would belong to stays closed to them
        var open = async () => await svc.RequireAsync(company, friend, file.Id, WorkIqService.Viewer, CancellationToken.None);
        await open.Should().ThrowAsync<WorkIqException>();

        NothingOnConsole();
        NoMarkerInLogs(sink);
    }

    // ---- A3, A6: in-file comments ----

    [Fact]
    public async Task Unreadable_in_file_comments_are_a_warning_and_the_list_is_empty()
    {
        const long company = 770102, owner = 10;
        var sink = new Sink();
        var db = NewDb();
        Person(db, company, owner, "Olive Owner");
        var file = new WorkIqFileDb
        {
            Id = Guid.NewGuid(), CompanyId = company, OwnerUserId = owner, Name = $"{Marker}.docx", Kind = "document",
            StorageKey = "gone/missing.docx", StorageProvider = "local", Version = 1,
        };
        db.WorkIqFiles.Add(file);
        await db.SaveChangesAsync();
        var services = new ServiceCollection().AddSingleton<ILogger<WorkIqComments>>(new CapturingLogger<WorkIqComments>(sink)).BuildServiceProvider();
        var indexer = new WorkIqIndexer(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WorkIqIndexer>.Instance);
        var svc = new WorkIqService(db, Config(), new Env(), indexer, services);
        var comments = new WorkIqComments(db, svc, null!, services);

        var threads = await comments.ListAsync(company, owner, file.Id, CancellationToken.None);

        threads.Should().BeEmpty();
        var w = sink.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning && e.Category == nameof(WorkIqComments)).Subject;
        w.Exception.Should().NotBeNull();
        w.Fields.Should().ContainKey("FileId").WhoseValue.Should().Be(file.Id.ToString());
        NothingOnConsole();
        NoMarkerInLogs(sink);
    }

    // ---- A4, A6: mention scan ----

    private static byte[] DocxWithComment(string text)
    {
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
        using (var w = new StreamWriter(zip.CreateEntry("word/comments.xml").Open()))
            w.Write($"<w:comments xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:comment w:id=\"1\"><w:p><w:r><w:t>{text}</w:t></w:r></w:p></w:comment></w:comments>");
        return ms.ToArray();
    }

    [Fact]
    public async Task Mention_scan_failure_is_a_warning_through_the_logger_passed_in()
    {
        var sink = new Sink();
        var logger = new CapturingLogger<WorkIqService>(sink);
        var fileId = Guid.NewGuid();
        // the database is not registered, so the background scan fails once it finds a new @mention
        var services = new ServiceCollection().BuildServiceProvider();

        WorkIqMentionScan.Queue(services, 770105, 10, fileId, $"{Marker}.docx", null, DocxWithComment($"hello @ana {Marker}"), logger);
        await WaitForAsync(sink, 1);

        var w = sink.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning).Subject;
        w.Exception.Should().NotBeNull();
        w.Fields.Should().ContainKey("FileId").WhoseValue.Should().Be(fileId.ToString());
        NothingOnConsole();
        NoMarkerInLogs(sink);
    }

    // ---- A5, A6: access request ----

    private async Task<(Sink Sink, WorkIqController Controller, Guid FileId)> RequestSetupAsync(long company, long owner, long asker, bool recordWorks)
    {
        var sink = new Sink();
        var db = NewDb();
        Person(db, company, owner, "Olive Owner"); Person(db, company, asker, "Ana Asker");
        var file = new WorkIqFileDb { Id = Guid.NewGuid(), CompanyId = company, OwnerUserId = owner, Name = $"{Marker}.docx", Kind = "document", StorageKey = "x", Version = 1 };
        db.WorkIqFiles.Add(file);
        await db.SaveChangesAsync();
        var sc = new ServiceCollection()
            .AddSingleton(db).AddSingleton<ILogger<WorkIqController>>(new CapturingLogger<WorkIqController>(sink));
        if (recordWorks)
        {
            // the mail service is missing, so the notifier answers "couldn't be sent" instead of sending
            var notify = new WorkIqNotify(db, null!, Config(), NullLogger<WorkIqNotify>.Instance);
            var indexer = new WorkIqIndexer(sc.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<WorkIqIndexer>.Instance);
            var svc = new WorkIqService(db, Config(), new Env(), indexer);
            sc.AddSingleton(notify).AddSingleton(new WorkIqAccessRequests(db, svc, notify));
        }
        var provider = sc.BuildServiceProvider();
        var controller = new WorkIqController(null!, null!, null!, null!, null!, null!, new Me(company, asker), null!)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = provider } },
        };
        return (sink, controller, file.Id);
    }

    private static async Task WaitForAsync(Sink sink, int count)
    {
        for (var i = 0; i < 100 && sink.Entries.Count < count; i++) await Task.Delay(50);
    }

    [Fact]
    public async Task Access_request_that_cannot_be_sent_is_a_warning_and_the_person_still_sees_sent()
    {
        const long company = 770103, owner = 10, asker = 12;
        var (sink, controller, fileId) = await RequestSetupAsync(company, owner, asker, recordWorks: true);

        var result = controller.RequestAccess(fileId, new WorkIqController.WorkIqRequestPayload { Role = "viewer", Message = $"please {Marker}" },
            controller.HttpContext.RequestServices.GetRequiredService<IServiceScopeFactory>());
        await WaitForAsync(sink, 1);

        result.Should().BeOfType<OkObjectResult>().Which.Value!.ToString().Should().Contain("sent = True");
        var w = sink.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning).Subject;
        w.Fields.Should().ContainKey("FileId").WhoseValue.Should().Be(fileId.ToString());
        w.Fields.Should().ContainKey("UserId").WhoseValue.Should().Be(asker.ToString());
        NothingOnConsole();
        NoMarkerInLogs(sink);
    }

    [Fact]
    public async Task Access_request_that_throws_is_a_warning_with_the_exception_and_the_person_still_sees_sent()
    {
        const long company = 770104, owner = 10, asker = 12;
        var (sink, controller, fileId) = await RequestSetupAsync(company, owner, asker, recordWorks: false);   // the requests service is missing, so the background work throws

        var result = controller.RequestAccess(fileId, new WorkIqController.WorkIqRequestPayload { Role = "viewer", Message = $"please {Marker}" },
            controller.HttpContext.RequestServices.GetRequiredService<IServiceScopeFactory>());
        await WaitForAsync(sink, 1);

        result.Should().BeOfType<OkObjectResult>().Which.Value!.ToString().Should().Contain("sent = True");
        var w = sink.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning).Subject;
        w.Exception.Should().NotBeNull();
        w.Fields.Should().ContainKey("FileId").WhoseValue.Should().Be(fileId.ToString());
        w.Fields.Should().ContainKey("UserId").WhoseValue.Should().Be(asker.ToString());
        NothingOnConsole();
        NoMarkerInLogs(sink);
    }
}

[CollectionDefinition("WorkIqConsole", DisableParallelization = true)]
public sealed class WorkIqConsoleCollection { }
