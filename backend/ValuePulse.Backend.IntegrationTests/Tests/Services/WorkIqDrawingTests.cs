using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Drawings in WorkIQ: content rules, access, export, versions, documents, MCP and audit.</summary>
public sealed class WorkIqDrawingTests : IDisposable
{
    private const long Company = 1, Owner = 10, Viewer = 13, Commenter = 15, Stranger = 16;
    private const string Flow = "flowchart TD\n  A[CEO] --> B[Agent registry]";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vp-drawings-" + Guid.NewGuid().ToString("N"));
    private readonly DbContextOptions<AppDbContext> _options;
    private IConfiguration _config = null!;
    private readonly AppDbContext _db;
    private readonly RecordingAudit _audit;
    private readonly ServiceProvider _services;
    private readonly WorkIqService _files;
    private readonly WorkIqDrawings _drawings;
    private readonly CancellationToken _ct = CancellationToken.None;

    public WorkIqDrawingTests()
    {
        _options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        _db = new AppDbContext(_options);
        foreach (var (id, name) in new[] { (Owner, "Olive Owner"), (Viewer, "Bea Viewer"), (Commenter, "Ana Commenter"), (Stranger, "Tom Stranger") })
            _db.Users.Add(new() { Id = id, CompanyId = Company, Name = name, Email = $"u{id}@example.test", Status = "active" });
        _db.SaveChanges();
        _audit = new RecordingAudit(_db);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["WorkIq:LocalRoot"] = _root, ["Collab:AppUrl"] = "https://app.example.test",
        }).Build();
        var services = new ServiceCollection().AddSingleton<AccessEventLog>(_audit);
        _services = services.BuildServiceProvider();
        var indexer = new WorkIqIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WorkIqIndexer>.Instance);
        _files = new WorkIqService(_db, config, new Env(), indexer, _services);
        _drawings = new WorkIqDrawings(_files, _db, config);
        _config = config;
    }

    /// <summary>Another request: its own database context and services, over the same database and storage.</summary>
    private (WorkIqService Files, WorkIqDrawings Drawings) OtherRequest()
    {
        var db = new AppDbContext(_options);
        var indexer = new WorkIqIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WorkIqIndexer>.Instance);
        var files = new WorkIqService(db, _config, new Env(), indexer, _services);
        return (files, new WorkIqDrawings(files, db, _config));
    }

    public void Dispose()
    {
        _services.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();

    private static JsonElement Scene(string second = "Agent registry") => Json("""
        {"elements":[
          {"id":"a","type":"rectangle"},{"id":"at","type":"text","containerId":"a","text":"CEO"},
          {"id":"b","type":"rectangle"},{"id":"bt","type":"text","containerId":"b","text":"SECOND"},
          {"id":"c","type":"arrow","startBinding":{"elementId":"a"},"endBinding":{"elementId":"b"}},
          {"id":"gone","type":"rectangle","isDeleted":true}
        ],"appState":{},"files":{}}
        """.Replace("SECOND", second));

    private static byte[] PngBytes(int width, int height)
    {
        var b = new byte[40];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(b, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(16), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(20), height);
        return b;
    }

    private static string Png(int width = 200, int height = 100) => Convert.ToBase64String(PngBytes(width, height));
    private const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"1\" height=\"1\"/></svg>";

    private Task<WorkIqDrawingDto> Create(WorkIqDrawingPayload? p = null) =>
        _drawings.CreateAsync(Company, Owner, p ?? new() { Name = "factory-test Org chart", Excalidraw = Scene(), Png = Png(), Svg = Svg }, _ct);

    private Task Share(Guid id, long person, string role) => _files.SetShareAsync(Company, Owner, id, person, role, _ct);

    private static async Task Refused(Func<Task> act, int status) =>
        (await act.Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(status);

    [Theory]
    [InlineData("flowchart TD\n A-->B")]
    [InlineData("%% note\ngraph LR; A-->B")]
    [InlineData("---\ntitle: Org\n---\nsequenceDiagram\n Alice->>Bob: hi")]
    [InlineData("classDiagram\n class Agent")]
    public void Flowchart_sequence_and_class_text_is_accepted(string text) =>
        FluentActions.Invoking(() => WorkIqDrawingFile.CheckMermaid(text)).Should().NotThrow();

    [Theory]
    [InlineData("gantt\n title Plan", "gantt")]
    [InlineData("pie\n \"a\": 1", "pie")]
    [InlineData("flowchart TD", "no boxes")]
    [InlineData("hello there", "hello")]
    [InlineData("  ", "empty")]
    public void Other_text_is_refused_with_a_reason(string text, string reason) =>
        FluentActions.Invoking(() => WorkIqDrawingFile.CheckMermaid(text)).Should().Throw<WorkIqException>()
            .Where(e => e.Status == 400 && e.Message.Contains(reason));

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"/>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><a href=\"javascript:alert(1)\"/></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><image href=\"https://elsewhere.test/x.png\"/></svg>")]
    [InlineData("<!DOCTYPE svg [<!ENTITY x \"y\">]><svg/>")]
    [InlineData("<html/>")]
    public void An_svg_that_could_run_or_fetch_is_refused(string svg) =>
        FluentActions.Invoking(() => WorkIqDrawingFile.CheckSvg(svg)).Should().Throw<WorkIqException>();

    [Fact]
    public async Task Mermaid_makes_a_private_drawing_that_cannot_be_exported_until_drawn()
    {
        var d = await Create(new() { Name = "factory-test Org chart", Mermaid = Flow });

        d.Name.Should().Be("factory-test Org chart.excalidraw");
        d.Should().BeEquivalentTo(new { Version = 1, Role = "owner", Drawn = false, Pending = true, Mermaid = Flow },
            o => o.ExcludingMissingMembers());
        d.Description.Should().Contain("Not drawn yet");
        (await _files.GetAsync(Company, Owner, d.Id, _ct)).Kind.Should().Be("drawing");
        await Refused(() => _drawings.ExportAsync(Company, Owner, d.Id, "png", _ct), 409);
        await Refused(() => _drawings.GetAsync(Company, Stranger, d.Id, _ct), 404);
    }

    [Fact]
    public async Task A_refused_diagram_creates_nothing()
    {
        await Refused(() => Create(new() { Name = "x", Mermaid = "gantt\n title Plan" }), 400);
        _db.WorkIqFiles.Should().BeEmpty();
    }

    [Fact]
    public async Task The_description_names_every_box_and_connection()
    {
        var d = await Create();
        d.Description.Should().Be("2 boxes: CEO, Agent registry. Connections: CEO to Agent registry.");
        (await _drawings.GetAsync(Company, Owner, d.Id, _ct)).Description.Should().Be(d.Description);
    }

    [Fact]
    public void A_large_drawing_is_described_in_full()
    {
        var doc = WorkIqDrawingFile.New();
        var elements = doc["elements"]!.AsArray();
        for (var i = 0; i < 300; i++)
        {
            elements.Add(new System.Text.Json.Nodes.JsonObject { ["id"] = $"b{i}", ["type"] = "rectangle" });
            elements.Add(new System.Text.Json.Nodes.JsonObject { ["id"] = $"t{i}", ["type"] = "text", ["containerId"] = $"b{i}", ["text"] = $"Service number {i}" });
        }
        elements.Add(new System.Text.Json.Nodes.JsonObject
        {
            ["id"] = "last", ["type"] = "arrow",
            ["startBinding"] = new System.Text.Json.Nodes.JsonObject { ["elementId"] = "b298" },
            ["endBinding"] = new System.Text.Json.Nodes.JsonObject { ["elementId"] = "b299" },
        });

        var words = WorkIqDrawingFile.Describe(doc);

        words.Should().Contain("300 boxes: Service number 0,").And.Contain("Service number 299.")
            .And.EndWith("Connections: Service number 298 to Service number 299.");
    }

    [Fact]
    public async Task Export_returns_the_pictures_of_the_current_version_only()
    {
        var d = await Create();
        (await _drawings.ExportAsync(Company, Owner, d.Id, null, _ct)).ContentType.Should().Be("image/png");
        var svg = await _drawings.ExportAsync(Company, Owner, d.Id, "svg", _ct);
        svg.Name.Should().Be("factory-test Org chart.svg");
        Encoding.UTF8.GetString(svg.Bytes).Should().Be(Svg);
        await Refused(() => _drawings.ExportAsync(Company, Owner, d.Id, "pdf", _ct), 400);

        // a change without new pictures must not leave the old ones to be exported
        await _drawings.UpdateAsync(Company, Owner, d.Id, new() { Excalidraw = Scene("Registry") }, _ct);
        await Refused(() => _drawings.ExportAsync(Company, Owner, d.Id, "png", _ct), 409);
    }

    [Fact]
    public async Task New_mermaid_text_keeps_the_placed_shapes_and_a_stale_save_is_refused()
    {
        var d = await Create();
        var next = await _drawings.UpdateAsync(Company, Owner, d.Id, new() { Mermaid = Flow + "\n  B --> C[New]", BaseVersion = 1 }, _ct);

        next.Version.Should().Be(2);
        next.Pending.Should().BeTrue();
        next.Excalidraw!["elements"]!.AsArray().Should().HaveCount(6);
        await Refused(() => _drawings.UpdateAsync(Company, Owner, d.Id, new() { Excalidraw = Scene(), BaseVersion = 1 }, _ct), 409);
        (await _files.VersionsAsync(Company, Owner, d.Id, _ct)).Should().HaveCount(2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(null)]
    public async Task A_save_that_read_the_drawing_before_another_save_is_refused_and_the_first_one_stays(int? baseVersion)
    {
        var d = await Create();
        var late = OtherRequest();
        await late.Files.GetAsync(Company, Owner, d.Id, _ct);   // read before the first save landed
        await _drawings.UpdateAsync(Company, Owner, d.Id, new() { Excalidraw = Scene("First"), BaseVersion = 1 }, _ct);

        await Refused(() => late.Drawings.UpdateAsync(Company, Owner, d.Id, new() { Excalidraw = Scene("Second"), BaseVersion = baseVersion }, _ct), 409);

        var now = await OtherRequest().Drawings.GetAsync(Company, Owner, d.Id, _ct);
        now.Version.Should().Be(2);
        now.Description.Should().Contain("First").And.NotContain("Second");
    }

    [Fact]
    public async Task Two_saves_at_once_from_the_same_version_give_one_winner_and_one_conflict()
    {
        for (var round = 0; round < 10; round++)
        {
            var d = await Create();
            var saves = new[] { "Left", "Right" }.Select(word =>
            {
                var request = OtherRequest();
                return Task.Run(() => request.Drawings.UpdateAsync(Company, Owner, d.Id, new() { Excalidraw = Scene(word), BaseVersion = 1 }, _ct));
            }).ToList();

            await Refused(() => Task.WhenAll(saves), 409);

            var winner = await saves.Single(t => t.IsCompletedSuccessfully);
            var stored = await OtherRequest().Drawings.GetAsync(Company, Owner, d.Id, _ct);
            stored.Version.Should().Be(2);
            stored.Description.Should().Be(winner.Description);
        }
    }

    [Fact]
    public async Task A_save_through_the_file_route_never_overwrites_a_version_saved_meanwhile()
    {
        var d = await Create();
        var late = OtherRequest();
        await late.Files.GetAsync(Company, Owner, d.Id, _ct);
        await _drawings.UpdateAsync(Company, Owner, d.Id, new() { Excalidraw = Scene("First") }, _ct);

        var upload = WorkIqDrawingFile.Bytes(WorkIqDrawingFile.New());
        (await late.Files.SaveContentAsync(Company, Owner, d.Id, new MemoryStream(upload), _ct)).Version.Should().Be(3);

        var (second, _, _) = await OtherRequest().Files.ReadVersionAsync(Company, Owner, d.Id, 2, _ct);
        await using (second) (await new StreamReader(second).ReadToEndAsync()).Should().Contain("First");
    }

    [Fact]
    public async Task Viewers_and_commenters_can_read_but_not_change_it()
    {
        var d = await Create();
        await Share(d.Id, Viewer, "viewer");
        await Share(d.Id, Commenter, "commenter");

        (await _drawings.GetAsync(Company, Viewer, d.Id, _ct)).Role.Should().Be("viewer");
        foreach (var person in new[] { Viewer, Commenter })
        {
            await Refused(() => _drawings.UpdateAsync(Company, person, d.Id, new() { Excalidraw = Scene("Mine") }, _ct), 403);
            // nor through the file's own content route
            await Refused(() => _files.SaveContentAsync(Company, person, d.Id, new MemoryStream(Encoding.UTF8.GetBytes("{}")), _ct), 403);
        }
        await Refused(() => _drawings.ExportAsync(Company, Stranger, d.Id, "png", _ct), 404);
        await Refused(() => _files.SetPublicLinkAsync(Company, Owner, d.Id, "viewer", _ct), 400);
    }

    private async Task<WorkIqFileDto> Document()
    {
        await using var blank = WorkIqTemplates.Open(".docx");
        return await _files.CreateFileAsync(Company, Owner, null, "factory-test PRD.docx", blank, _ct);
    }

    private async Task<Dictionary<string, byte[]>> Parts(Guid documentId)
    {
        var (s, _, _) = await _files.ReadAsync(Company, Owner, documentId, _ct);
        await using var _ = s;
        var copy = new MemoryStream();
        await s.CopyToAsync(copy);
        using var zip = new ZipArchive(copy, ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var es = e.Open();
            var m = new MemoryStream();
            es.CopyTo(m);
            return m.ToArray();
        });
    }

    [Fact]
    public async Task A_drawing_is_inserted_into_a_document_and_refreshed_after_it_changes()
    {
        var doc = await Document();
        var d = await Create();
        var before = await Parts(doc.Id);

        var saved = await _drawings.PutInDocumentAsync(Company, Owner, doc.Id, d.Id, false, _ct);

        saved.Version.Should().Be(2);
        var after = await Parts(doc.Id);
        var xml = Encoding.UTF8.GetString(after["word/document.xml"]);
        xml.Should().Contain("CEO to Agent registry").And.Contain($"WorkIQ drawing {d.Id}, version 1");
        Encoding.UTF8.GetString(after["word/_rels/document.xml.rels"]).Should().Contain($"https://app.example.test/workiq/file/{d.Id}?v=1");
        Encoding.UTF8.GetString(after["[Content_Types].xml"]).Should().Contain("image/png");
        after.Keys.Except(before.Keys).Should().ContainSingle().Which.Should().StartWith("word/media/vpdrawing-");
        var listed = (await _drawings.InDocumentAsync(Company, Owner, doc.Id, _ct)).Single();
        listed.Should().BeEquivalentTo(new { DrawingId = d.Id, InsertedVersion = 1, CurrentVersion = 1, OutOfDate = false });

        await _drawings.UpdateAsync(Company, Owner, d.Id, new() { Excalidraw = Scene("Registry"), Png = Png(400, 100) }, _ct);
        (await _drawings.InDocumentAsync(Company, Owner, doc.Id, _ct)).Single()
            .Should().BeEquivalentTo(new { InsertedVersion = 1, CurrentVersion = 2, OutOfDate = true, ChangedBy = "Olive Owner" });
        (await _drawings.DocumentImageAsync(Company, Owner, doc.Id, d.Id, _ct)).Should().Equal(PngBytes(200, 100));

        await _drawings.PutInDocumentAsync(Company, Owner, doc.Id, d.Id, true, _ct);

        (await _drawings.InDocumentAsync(Company, Owner, doc.Id, _ct)).Single().OutOfDate.Should().BeFalse();
        (await _drawings.DocumentImageAsync(Company, Owner, doc.Id, d.Id, _ct)).Should().Equal(PngBytes(400, 100));
        var refreshed = await Parts(doc.Id);
        refreshed.Keys.Count(k => k.StartsWith("word/media/vpdrawing-")).Should().Be(1, "the replaced picture is removed");
        Encoding.UTF8.GetString(refreshed["word/_rels/document.xml.rels"]).Should().Contain("?v=2").And.NotContain("?v=1");
    }

    [Fact]
    public async Task Inserting_needs_edit_on_the_document_and_access_to_the_drawing()
    {
        var doc = await Document();
        var d = await Create();
        await Share(doc.Id, Viewer, "viewer");
        await Share(d.Id, Viewer, "viewer");
        await Share(doc.Id, Commenter, "editor");

        await Refused(() => _drawings.PutInDocumentAsync(Company, Viewer, doc.Id, d.Id, false, _ct), 403);
        await Refused(() => _drawings.PutInDocumentAsync(Company, Viewer, doc.Id, d.Id, true, _ct), 403);
        await Refused(() => _drawings.PutInDocumentAsync(Company, Commenter, doc.Id, d.Id, false, _ct), 404);

        // a reader of the document who can't open the drawing learns nothing more than the picture shows
        await _drawings.PutInDocumentAsync(Company, Owner, doc.Id, d.Id, false, _ct);
        var seen = (await _drawings.InDocumentAsync(Company, Commenter, doc.Id, _ct)).Single();
        seen.Name.Should().BeNull();
        seen.CurrentVersion.Should().BeNull();
    }

    [Fact]
    public async Task An_uploaded_file_with_odd_content_is_read_safely()
    {
        const string odd = """{"elements":[{"id":"c","type":"arrow","startBinding":"x"}],"valuepulse":{"png":"not base64"}}""";
        var file = await _files.CreateFileAsync(Company, Owner, null, "factory-test up.excalidraw", new MemoryStream(Encoding.UTF8.GetBytes(odd)), _ct);

        (await _drawings.GetAsync(Company, Owner, file.Id, _ct)).Drawn.Should().BeFalse();
        await Refused(() => _drawings.ExportAsync(Company, Owner, file.Id, "png", _ct), 409);
    }

    [Fact]
    public async Task Each_step_is_audited_under_the_person_who_did_it()
    {
        var doc = await Document();
        var d = await Create();
        await Share(d.Id, Commenter, "editor");
        await _drawings.UpdateAsync(Company, Commenter, d.Id, new() { Excalidraw = Scene("Registry"), Png = Png() }, _ct);
        await _drawings.ExportAsync(Company, Owner, d.Id, "png", _ct);
        await _drawings.PutInDocumentAsync(Company, Owner, doc.Id, d.Id, false, _ct);
        await _drawings.PutInDocumentAsync(Company, Owner, doc.Id, d.Id, true, _ct);

        _audit.Events.Select(e => (e.Action, e.UserId)).Should().Equal(
            ("drawing.create", (long?)Owner), ("drawing.share", Owner), ("drawing.edit", Commenter), ("drawing.export", Owner),
            ("drawing.insert", Owner), ("drawing.refresh", Owner));
        _audit.Events.Should().OnlyContain(e => e.Kind == "drawing" && e.ResourceId == d.Id.ToString()
            && e.Detail!.StartsWith("{\"_name\":\"factory-test Org chart.excalidraw\""));
    }

    private async Task<JsonElement> Mcp(long user, string method, object? parameters, params string[] scopes)
    {
        var request = new ServiceCollection().AddSingleton<AccessEventLog>(_audit).AddSingleton(_drawings)
            .AddSingleton(new WorkIqComments(_db, _files, null!)).BuildServiceProvider();
        var mcp = new OntologyMcpController(null!, null!, null!, null!, null!, _db, new Me(user))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    RequestServices = request,
                    User = new ClaimsPrincipal(new ClaimsIdentity(scopes.Select(s => new Claim("scope", "workiq:" + s)), "test")),
                },
            },
        };
        var body = JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = 1, method, @params = parameters });
        var reply = (ContentResult)await mcp.Post(body, _ct);
        return Json(reply.Content!).GetProperty("result");
    }

    private Task<JsonElement> Tool(long user, string name, object arguments, params string[] scopes) =>
        Mcp(user, "tools/call", new { name, arguments }, scopes.Length > 0 ? scopes : new[] { "workiqAccess", "workiqFileCreate" });

    private static string Text(JsonElement result) => result.GetProperty("content")[0].GetProperty("text").GetString()!;

    [Fact]
    public async Task Mcp_lists_the_drawing_tools_and_holds_them_to_the_same_permissions()
    {
        var tools = (await Mcp(Owner, "tools/list", null)).GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString());
        tools.Should().Contain(new[] { "create_drawing", "get_drawing", "update_drawing", "comment_drawing", "export_drawing" });

        var made = await Tool(Owner, "create_drawing", new { name = "factory-test mcp", mermaid = Flow });
        made.GetProperty("isError").GetBoolean().Should().BeFalse();
        var id = Json(Text(made)).GetProperty("id").GetGuid();

        (await Tool(Owner, "update_drawing", new { drawing_id = id, excalidraw = Scene() })).GetProperty("isError").GetBoolean().Should().BeFalse();
        Text(await Tool(Owner, "get_drawing", new { drawing_id = id })).Should().Contain("CEO to Agent registry");
        Text(await Tool(Owner, "export_drawing", new { drawing_id = id })).Should().Contain("drawn yet");

        await Share(id, Viewer, "viewer");
        (await Tool(Viewer, "update_drawing", new { drawing_id = id, mermaid = Flow })).GetProperty("isError").GetBoolean().Should().BeTrue();
        Text(await Tool(Stranger, "get_drawing", new { drawing_id = id })).Should().Contain("not found");
        Text(await Tool(Owner, "create_drawing", new { name = "x", mermaid = Flow }, "workiqAccess")).Should().Contain("role doesn");
        Text(await Tool(Owner, "get_drawing", new { drawing_id = id }, "other")).Should().Contain("role doesn");
    }

    [Fact]
    public async Task Each_drawing_version_is_stored_under_a_key_no_other_writer_can_use()
    {
        var d = await Create();
        await _drawings.UpdateAsync(Company, Owner, d.Id, new() { Excalidraw = Scene("First"), BaseVersion = 1 }, _ct);
        await _drawings.UpdateAsync(Company, Owner, d.Id, new() { Excalidraw = Scene("Second"), BaseVersion = 2 }, _ct);

        var keys = await _db.WorkIqFileVersions.Where(v => v.FileId == d.Id).OrderBy(v => v.Version).Select(v => new { v.Version, v.StorageKey }).ToListAsync();
        keys.Should().HaveCount(3);
        // a writer on another server working from the same version number would get the same plain key: saves don't use it
        keys.Where(k => k.Version > 1).Should().OnlyContain(k => k.StorageKey != WorkIqStorageKeys.For(Company, d.Id, k.Version)
            && k.StorageKey.StartsWith(WorkIqStorageKeys.For(Company, d.Id, k.Version) + "-"));
        var (first, _, _) = await _files.ReadVersionAsync(Company, Owner, d.Id, 2, _ct);
        await using (first) (await new StreamReader(first).ReadToEndAsync()).Should().Contain("First").And.NotContain("Second");
    }

    [Fact]
    public async Task A_save_the_database_refuses_because_another_server_saved_that_version_is_a_conflict_and_leaves_no_bytes()
    {
        var d = await Create();
        var blobs = Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Length;
        var refusing = new RefuseVersion(d.Id, 2);
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>(_options).AddInterceptors(refusing).Options);
        var indexer = new WorkIqIndexer(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WorkIqIndexer>.Instance);
        var server = new WorkIqDrawings(new WorkIqService(db, _config, new Env(), indexer, _services), db, _config);

        (await FluentActions.Awaiting(() => server.UpdateAsync(Company, Owner, d.Id, new() { Excalidraw = Scene("Lost"), BaseVersion = 1 }, _ct))
            .Should().ThrowAsync<WorkIqException>()).Which.Status.Should().Be(409);

        refusing.Refused.Should().BeTrue();
        var now = await OtherRequest().Drawings.GetAsync(Company, Owner, d.Id, _ct);
        now.Version.Should().Be(1);
        now.Description.Should().NotContain("Lost");
        Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Length.Should().Be(blobs, "the refused save's bytes are removed");
    }

    /// <summary>The unique (file, version) index of a relational database, refusing one commit as if another server had made it first.</summary>
    private sealed class RefuseVersion(Guid file, int version) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public bool Refused { get; private set; }
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData data, Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken ct = default)
        {
            if (!Refused && data.Context!.ChangeTracker.Entries<WorkIqFileVersionDb>()
                    .Any(e => e.State == EntityState.Added && e.Entity.FileId == file && e.Entity.Version == version))
            {
                Refused = true;
                throw new DbUpdateException("duplicate key value violates unique constraint \"IX_WorkIqFileVersions_FileId_Version\"");
            }
            return base.SavingChangesAsync(data, result, ct);
        }
    }

    private static byte[] Blank()
    {
        using var s = WorkIqTemplates.Open(".docx");
        var m = new MemoryStream();
        s.CopyTo(m);
        return m.ToArray();
    }

    private static string DocumentXml(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        using var r = new StreamReader(zip.GetEntry("word/document.xml")!.Open());
        return r.ReadToEnd();
    }

    private static byte[] ChangeDocumentXml(byte[] docx, Func<System.Xml.Linq.XDocument, bool> change)
    {
        var buffer = new MemoryStream();
        buffer.Write(docx);
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Update, leaveOpen: true))
        {
            var entry = zip.GetEntry("word/document.xml")!;
            System.Xml.Linq.XDocument x;
            using (var s = entry.Open()) x = System.Xml.Linq.XDocument.Load(s);
            change(x).Should().BeTrue();
            entry.Delete();
            using var w = zip.CreateEntry("word/document.xml").Open();
            x.Save(w);
        }
        return buffer.ToArray();
    }

    private static readonly System.Xml.Linq.XNamespace DmlA = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly System.Xml.Linq.XNamespace DmlPic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private static readonly System.Xml.Linq.XNamespace DmlWp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    [Fact]
    public void An_inserted_picture_carries_its_link_on_the_picture_itself_as_well_as_on_its_frame()
    {
        var id = Guid.NewGuid();
        var docx = WorkIqDocDrawings.Insert(Blank(), id, 1, "Org chart", "CEO to Agent registry.", $"https://app.example.test/workiq/file/{id}?v=1", PngBytes(200, 100));

        var x = System.Xml.Linq.XDocument.Parse(DocumentXml(docx));
        var picture = x.Descendants(DmlPic + "cNvPr").Single().Element(DmlA + "hlinkClick");
        var frame = x.Descendants(DmlWp + "docPr").Single().Element(DmlA + "hlinkClick");
        picture.Should().NotBeNull("Word reads a picture's link from pic:cNvPr");
        frame.Should().NotBeNull();
        System.Xml.Linq.XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        ((string?)picture!.Attribute(rel + "id")).Should().NotBeNullOrEmpty().And.Be((string?)frame!.Attribute(rel + "id"));
        WorkIqDocDrawings.List(docx).Should().Equal(new WorkIqDocDrawings.Embed(id, 1));
    }

    [Fact]
    public void A_picture_whose_link_was_changed_to_point_elsewhere_is_not_taken_for_the_drawing()
    {
        var id = Guid.NewGuid();
        var docx = WorkIqDocDrawings.Insert(Blank(), id, 1, "Org chart", "CEO.", $"https://app.example.test/workiq/file/{id}?v=1", PngBytes(200, 100));
        // someone points the picture's link at another page: the alternative text still names the drawing
        var rewired = WorkIqDocDrawings.Refresh(docx, id, 1, "Org chart", "CEO.", "https://elsewhere.example/page", PngBytes(200, 100));

        WorkIqDocDrawings.List(rewired).Should().BeEmpty();
        FluentActions.Invoking(() => WorkIqDocDrawings.Refresh(rewired, id, 2, "Org chart", "CEO.", $"https://app.example.test/workiq/file/{id}?v=2", PngBytes(200, 100)))
            .Should().Throw<WorkIqException>().Where(e => e.Status == 404);
    }

    [Fact]
    public void A_picture_an_editor_stripped_of_links_is_found_from_its_text_and_refreshing_puts_the_link_back_on_the_picture()
    {
        var id = Guid.NewGuid();
        var docx = WorkIqDocDrawings.Insert(Blank(), id, 1, "Org chart", "CEO.", $"https://app.example.test/workiq/file/{id}?v=1", PngBytes(200, 100));
        var stripped = ChangeDocumentXml(docx, x =>
        {
            var links = x.Descendants(DmlA + "hlinkClick").ToList();
            links.ForEach(l => l.Remove());
            return links.Count == 2;
        });
        WorkIqDocDrawings.List(stripped).Should().Equal(new WorkIqDocDrawings.Embed(id, 1));

        var refreshed = WorkIqDocDrawings.Refresh(stripped, id, 2, "Org chart", "CEO.", $"https://app.example.test/workiq/file/{id}?v=2", PngBytes(400, 100));

        var x = System.Xml.Linq.XDocument.Parse(DocumentXml(refreshed));
        x.Descendants(DmlPic + "cNvPr").Single().Element(DmlA + "hlinkClick").Should().NotBeNull();
        x.Descendants(DmlWp + "docPr").Single().Element(DmlA + "hlinkClick").Should().NotBeNull();
        WorkIqDocDrawings.List(refreshed).Should().Equal(new WorkIqDocDrawings.Embed(id, 2));
    }

    [Fact]
    public async Task Mcp_comment_drawing_refuses_a_viewer_at_the_entry_point()
    {
        var d = await Create();
        await Share(d.Id, Viewer, "viewer");

        var reply = await Tool(Viewer, "comment_drawing", new { drawing_id = d.Id, text = "Looks wrong" });

        reply.GetProperty("isError").GetBoolean().Should().BeTrue();
        Text(reply).Should().Contain("comment access on this drawing");
        (await _db.WorkIqComments.CountAsync(c => c.FileId == d.Id)).Should().Be(0);
    }

    private sealed class Me(long user) : ICurrentUserContext
    {
        public long UserId => user;
        public long CompanyId => Company;
        public long RoleId => 1;
    }

    private sealed class RecordingAudit : AccessEventLog
    {
        public RecordingAudit(AppDbContext db) : base(db, new HttpContextAccessor(), new MemoryCache(new MemoryCacheOptions()), NullLogger<AccessEventLog>.Instance) { }
        public List<(string Kind, string ResourceId, long? UserId, string Action, string? Detail)> Events { get; } = new();
        public override Task WriteAsync(long companyId, string kind, string resourceId, long? userId, string action, bool allowed,
            string? via, Guid? grantId = null, string? detail = null, bool collapse = true, CancellationToken ct = default, long? rows = null)
        {
            if (kind == "drawing") Events.Add((kind, resourceId, userId, action, detail));
            return Task.CompletedTask;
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
}
