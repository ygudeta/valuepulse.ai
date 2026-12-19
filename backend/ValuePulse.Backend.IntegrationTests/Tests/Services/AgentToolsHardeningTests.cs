using System.IO.Compression;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Mcp;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.WorkIq;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// The agent tools under pressure: a huge or hostile document is refused or cut without being read whole, a query's
/// answer stays within its byte cap (column names and escaping included) and stops at its deadline, lineage shows only
/// what the lineage screen would, the Tools panel follows the Agents page's rule, every REST call leaves an audit row
/// (malformed ones included), and every code a call can answer is in the published list.
/// </summary>
public class AgentToolsHardeningTests
{
    private const long Company = 10, Other = 20, Tempo = 112; // own rate allowance: the limiter is shared across test classes

    private sealed class Ctx : ICurrentUserContext
    {
        public long UserId { get; set; } = Tempo;
        public long CompanyId { get; set; } = Company;
        public long RoleId => 2;
    }

    /// <summary>Product permissions decided per product and permission key; everything else allowed.</summary>
    private sealed class Gate : IResourceAccessEvaluator
    {
        public Func<long, string, bool> Product = (_, _) => true;
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(Product(productId, permissionKey));
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(true);
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(string resourceKind, IReadOnlyCollection<string> resourceIds,
            IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>>(resourceIds.ToDictionary(i => i, _ => (IReadOnlyDictionary<string, bool>)new Dictionary<string, bool>()));
    }

    private sealed class OpenTables : ITableAccessGuard
    {
        public Task<string?> DenyReasonAsync(string tableKey, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<HashSet<string>> HiddenTableKeysAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(new HashSet<string>());
    }

    /// <summary>WorkIQ with one file whose content stream the test decides.</summary>
    private sealed class Files : WorkIqService
    {
        public Func<Stream> Open = () => Stream.Null;
        public string Name = "factory-test.txt", Type = "text/plain";
        public Files(AppDbContext db) : base(db, null!, null!, null!) { }
        public override Task<(Stream Content, string Name, string ContentType)> ReadAsync(long companyId, long userId, Guid id, CancellationToken ct, bool markOpened = true) =>
            Task.FromResult((Open(), Name, Type));
    }

    /// <summary>A very long stream that fails the test if it is read further than allowed.</summary>
    private sealed class Tripwire(long length, long readLimit, byte[] pattern) : Stream
    {
        public long Delivered;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => Delivered; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - Delivered);
            if (Delivered + n > readLimit) throw new InvalidOperationException($"read past {readLimit} bytes: the file was buffered");
            for (var i = 0; i < n; i++) buffer[offset + i] = pattern[(Delivered + i) % pattern.Length];
            Delivered += n;
            return n;
        }
    }

    /// <summary>The data source: offers rows to the budget as a streaming source does, or never answers until cancelled.</summary>
    public class Source : DispatchProxy
    {
        public int Rows, Produced;
        public Func<int, object?> Value = i => i;
        public List<string> Columns = new() { "id", "value" };
        public bool Hang, ThrowOwnErrorOnCancel;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != nameof(IOntologyGraphExplorerService.RunReadOnlyAsync)) throw new NotSupportedException(method?.Name);
            var budget = (AgentQueryBudget)args![2]!;
            var ct = (CancellationToken)args[3]!;
            if (Hang) return HangAsync(ct);
            budget.Start(Columns);
            for (var i = 0; i < Rows && !budget.Done; i++)
            {
                Produced++;
                budget.Add(new List<object?> { i, Value(i) });
            }
            return Task.CompletedTask;
        }

        private async Task HangAsync(CancellationToken ct)
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) when (ThrowOwnErrorOnCancel) { throw new InvalidOperationException("driver: statement cancelled"); }
        }
    }

    private sealed class Tools : AgentToolService
    {
        public Tools(AppDbContext db, IResourceAccessEvaluator gate, IServiceProvider sp, ICurrentUserContext me) : base(db, gate, sp, me) { }
        public TimeSpan Deadline = TimeSpan.FromSeconds(30);
        public HashSet<string> CompanyTables = new();
        public Dictionary<string, string> TableNames = new();
        protected override TimeSpan QueryTimeout => Deadline;
        protected override Task<McpWidgetSql.Scope> ScopeAsync(long productId, bool manager, CancellationToken ct) =>
            Task.FromResult(new McpWidgetSql.Scope(new[] { "db.public.sales" }, true, new[] { "id", "value" }));
        protected override Task<List<string>> OwnersOnlyAsync(long productId, bool manager) => Task.FromResult(new List<string>());
        protected override Task<string?> ProductPlatformAsync(long productId, CancellationToken ct) => Task.FromResult<string?>("postgres");
        protected override Task<bool> StrictReadOnlyAsync(string sql, string dialect, CancellationToken ct) => Task.FromResult(true);
        protected override Task<bool> TableInCompanyAsync(string tableKey, CancellationToken ct) => Task.FromResult(CompanyTables.Contains(tableKey));
        protected override Task<string?> TableNameAsync(string tableKey) => Task.FromResult(TableNames.GetValueOrDefault(tableKey));
        protected override Task<List<UsageItem>> DownstreamAsync(long productId, ClaimsPrincipal user, CancellationToken ct) => Task.FromResult(new List<UsageItem>());
    }

    private sealed class Rig
    {
        public AppDbContext Db = null!;
        public Gate Gate = new();
        public Files Files = null!;
        public Source Source = null!;
        public Tools Tools = null!;
        public ServiceProvider Services = null!;
        public long Product;
    }

    private static readonly ClaimsPrincipal Agent = new(new ClaimsIdentity(new[]
    {
        new Claim("scope", "workiq:workiqAccess"), new Claim("scope", "products:productQuery"), new Claim("scope", "products:productLineageRead"),
    }, "test"));

    private static async Task<Rig> MakeAsync()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        var proxy = DispatchProxy.Create<IOntologyGraphExplorerService, Source>();
        services.AddSingleton(proxy);
        services.AddSingleton<ITableAccessGuard>(new OpenTables());
        var holder = new Rig();
        services.AddSingleton<WorkIqService>(sp => holder.Files);
        var sp = services.BuildServiceProvider();
        var db = sp.GetRequiredService<AppDbContext>();
        var product = new ProductDB { CompanyId = Company, Name = "factory-test sales", Kit = "asset", Status = "active", OwnerId = 1 };
        db.Products.Add(product);
        await db.SaveChangesAsync();
        AgentToolService.ResetRate(Tempo);
        holder.Db = db;
        holder.Files = new Files(db);
        holder.Source = (Source)(object)proxy;
        holder.Services = sp;
        holder.Product = product.Id;
        holder.Tools = new Tools(db, holder.Gate, sp, new Ctx());
        return holder;
    }

    private static Task<AgentToolOutcome> Call(Rig rig, string tool, object args, CancellationToken ct = default) =>
        rig.Tools.CallAsync(tool, JsonSerializer.SerializeToElement(args), Agent, ct);

    // ---- read_document: the cap is applied while reading ----

    [Fact]
    public async Task A_huge_text_file_is_cut_without_being_read_past_the_cap()
    {
        var rig = await MakeAsync();
        var stream = new Tripwire(500L * 1024 * 1024, AgentToolCatalogue.MaxDocumentBytes + 1, "factory-test line\n"u8.ToArray());
        rig.Files.Open = () => stream;
        var r = await Call(rig, "read_document", new { id = Guid.NewGuid() });
        r.Ok.Should().BeTrue(r.Message);
        stream.Delivered.Should().BeLessThanOrEqualTo(AgentToolCatalogue.MaxDocumentBytes + 1);
        var json = JsonSerializer.SerializeToElement(r.Value);
        json.GetProperty("truncated").GetBoolean().Should().BeTrue();
        AgentToolCaps.Bytes(r.Value).Should().BeLessThanOrEqualTo(AgentToolCatalogue.MaxDocumentBytes);
        r.Detail.Should().Contain("truncated yes");
    }

    [Fact]
    public async Task Multibyte_text_is_capped_in_bytes_and_never_split_inside_a_character()
    {
        var rig = await MakeAsync();
        var stream = new Tripwire(10L * 1024 * 1024, AgentToolCatalogue.MaxDocumentBytes + 1, Encoding.UTF8.GetBytes("日本語\"<é>"));
        rig.Files.Open = () => stream;
        var r = await Call(rig, "read_document", new { id = Guid.NewGuid() });
        r.Ok.Should().BeTrue(r.Message);
        AgentToolCaps.Bytes(r.Value).Should().BeLessThanOrEqualTo(AgentToolCatalogue.MaxDocumentBytes);
        var text = JsonSerializer.SerializeToElement(r.Value).GetProperty("text").GetString()!;
        text.Should().NotContain("�").And.StartWith("日本語");
        text.Length.Should().BeGreaterThan(1000);
    }

    [Fact]
    public async Task A_small_text_file_is_returned_whole()
    {
        var rig = await MakeAsync();
        rig.Files.Open = () => new MemoryStream(Encoding.UTF8.GetBytes("factory-test: quarterly revenue grew"));
        var r = await Call(rig, "read_document", new { id = Guid.NewGuid() });
        var json = JsonSerializer.SerializeToElement(r.Value);
        json.GetProperty("text").GetString().Should().Be("factory-test: quarterly revenue grew");
        json.GetProperty("truncated").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task A_word_file_over_the_size_limit_is_refused_before_anything_is_read()
    {
        var rig = await MakeAsync();
        var stream = new Tripwire(AgentToolCatalogue.MaxDocxFileBytes + 1, 0, new byte[] { 0 });
        rig.Files.Open = () => stream;
        rig.Files.Name = "factory-test big.docx";
        var r = await Call(rig, "read_document", new { id = Guid.NewGuid() });
        (r.Code, r.Result).Should().Be(("cap_exceeded", "denied"));
        stream.Delivered.Should().Be(0);
    }

    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private static MemoryStream Docx(Action<Stream> writeDocumentXml)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var s = zip.CreateEntry("word/document.xml", CompressionLevel.SmallestSize).Open();
            writeDocumentXml(s);
        }
        ms.Position = 0;
        return ms;
    }

    private static MemoryStream Docx(string xml) => Docx(s => s.Write(Encoding.UTF8.GetBytes(xml)));

    [Fact]
    public async Task A_word_file_is_read_with_its_tabs_and_paragraphs()
    {
        var rig = await MakeAsync();
        rig.Files.Name = "factory-test note.docx";
        rig.Files.Open = () => Docx($"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:r><w:t>Hello</w:t><w:tab/><w:t>world</w:t></w:r></w:p><w:p><w:r><w:t>Second</w:t></w:r></w:p></w:body></w:document>");
        var r = await Call(rig, "read_document", new { id = Guid.NewGuid() });
        r.Ok.Should().BeTrue(r.Message);
        JsonSerializer.SerializeToElement(r.Value).GetProperty("text").GetString().Should().Be("Hello\tworld\nSecond");
    }

    [Fact]
    public async Task A_zip_bomb_word_file_is_refused_without_unpacking_it()
    {
        var rig = await MakeAsync();
        rig.Files.Name = "factory-test bomb.docx";
        // a few KB compressed, over 10 MB unpacked
        var bomb = Docx(s =>
        {
            s.Write(Encoding.UTF8.GetBytes($"<w:document xmlns:w=\"{W}\"><w:body>"));
            var chunk = Encoding.UTF8.GetBytes(new string(' ', 64 * 1024));
            for (var i = 0; i < 170; i++) s.Write(chunk);
            s.Write(Encoding.UTF8.GetBytes("</w:body></w:document>"));
        });
        bomb.Length.Should().BeLessThan(200 * 1024);
        rig.Files.Open = () => bomb;
        var r = await Call(rig, "read_document", new { id = Guid.NewGuid() });
        (r.Code, r.Result).Should().Be(("cap_exceeded", "denied"));
    }

    [Fact]
    public void An_archive_whose_document_part_lies_about_its_size_is_stopped_by_the_bounded_read()
    {
        // what the archive declares is checked first; the read itself is bounded too
        var bounded = new AgentToolCaps.BoundedReadStream(new MemoryStream(new byte[100]), 50);
        var act = () => bounded.CopyTo(Stream.Null);
        act.Should().Throw<AgentToolCaps.BoundedReadStream.LimitException>();
        new AgentToolCaps.BoundedReadStream(new MemoryStream(new byte[50]), 50).Invoking(s => s.CopyTo(Stream.Null)).Should().NotThrow();

        var big = Docx($"<w:document xmlns:w=\"{W}\"><w:body>{new string(' ', 5000)}</w:body></w:document>");
        var refused = () => AgentToolCaps.DocxText(big, 1000, 100);
        refused.Should().Throw<AgentToolException>().Which.Code.Should().Be("cap_exceeded");
    }

    [Fact]
    public async Task A_word_file_with_a_dtd_entity_expansion_is_refused()
    {
        var rig = await MakeAsync();
        rig.Files.Name = "factory-test laughs.docx";
        rig.Files.Open = () => Docx("<?xml version=\"1.0\"?><!DOCTYPE lolz [<!ENTITY lol \"lol\"><!ENTITY lol2 \"&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;\">]>"
                                    + $"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:r><w:t>&lol2;</w:t></w:r></w:p></w:body></w:document>");
        var r = await Call(rig, "read_document", new { id = Guid.NewGuid() });
        (r.Code, r.Result).Should().Be(("invalid_input", "failed"));
    }

    [Fact]
    public async Task A_word_file_with_much_text_is_cut_and_stays_within_the_cap()
    {
        var rig = await MakeAsync();
        rig.Files.Name = "factory-test long.docx";
        rig.Files.Open = () => Docx(s =>
        {
            s.Write(Encoding.UTF8.GetBytes($"<w:document xmlns:w=\"{W}\"><w:body>"));
            var p = Encoding.UTF8.GetBytes("<w:p><w:r><w:t>factory-test \"quoted\" paragraph with &lt;markup&gt; é</w:t></w:r></w:p>");
            for (var i = 0; i < 20_000; i++) s.Write(p);
            s.Write(Encoding.UTF8.GetBytes("</w:body></w:document>"));
        });
        var r = await Call(rig, "read_document", new { id = Guid.NewGuid() });
        r.Ok.Should().BeTrue(r.Message);
        JsonSerializer.SerializeToElement(r.Value).GetProperty("truncated").GetBoolean().Should().BeTrue();
        AgentToolCaps.Bytes(r.Value).Should().BeLessThanOrEqualTo(AgentToolCatalogue.MaxDocumentBytes);
    }

    // ---- run_query: byte cap while reading, and a deadline ----

    private static Task<AgentToolOutcome> Query(Rig rig, CancellationToken ct = default) =>
        Call(rig, "run_query", new { product_id = rig.Product, sql = "SELECT id, value FROM sales" }, ct);

    [Fact]
    public async Task Reading_stops_once_the_byte_budget_is_spent()
    {
        var rig = await MakeAsync();
        rig.Source.Rows = 100_000;
        rig.Source.Value = _ => new string('x', 5000);
        var r = await Query(rig);
        r.Ok.Should().BeTrue(r.Message);
        var json = JsonSerializer.SerializeToElement(r.Value);
        var kept = json.GetProperty("rowCount").GetInt32();
        json.GetProperty("truncated").GetBoolean().Should().BeTrue();
        rig.Source.Produced.Should().Be(kept + 1, "the source is not read past the first row that does not fit");
        AgentToolCaps.Bytes(r.Value).Should().BeLessThanOrEqualTo(AgentToolCatalogue.MaxBytes);
    }

    [Fact]
    public async Task Escaping_and_non_ascii_values_count_towards_the_cap()
    {
        var rig = await MakeAsync();
        rig.Source.Rows = 200;
        rig.Source.Value = _ => string.Concat(Enumerable.Repeat("\"<日>&\\\n", 400)); // each character written as up to 6 bytes
        var r = await Query(rig);
        r.Ok.Should().BeTrue(r.Message);
        JsonSerializer.SerializeToElement(r.Value).GetProperty("truncated").GetBoolean().Should().BeTrue();
        AgentToolCaps.Bytes(r.Value).Should().BeLessThanOrEqualTo(AgentToolCatalogue.MaxBytes);
    }

    [Fact]
    public async Task Very_long_column_names_count_towards_the_cap()
    {
        var rig = await MakeAsync();
        rig.Source.Rows = 10;
        rig.Source.Columns = Enumerable.Range(0, 40).Select(i => $"c{i}_" + new string('n', 10_000)).ToList();
        var r = await Query(rig);
        r.Ok.Should().BeTrue(r.Message);
        var json = JsonSerializer.SerializeToElement(r.Value);
        json.GetProperty("truncated").GetBoolean().Should().BeTrue();
        json.GetProperty("rowCount").GetInt32().Should().Be(0);
        AgentToolCaps.Bytes(r.Value).Should().BeLessThanOrEqualTo(AgentToolCatalogue.MaxBytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a driver that reports the cancellation as its own error
    public async Task A_query_running_past_its_deadline_is_cancelled_and_answers_timeout(bool driverError)
    {
        var rig = await MakeAsync();
        rig.Source.Hang = true;
        rig.Source.ThrowOwnErrorOnCancel = driverError;
        rig.Tools.Deadline = TimeSpan.FromMilliseconds(200);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var r = await Query(rig);
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        (r.Code, r.Result).Should().Be(("timeout", "failed"));
        r.Message.Should().Contain("stopped");
        r.Detail.Should().StartWith("code=timeout");
    }

    [Fact]
    public void The_published_deadline_is_30_seconds() => AgentToolCatalogue.QueryTimeoutSeconds.Should().Be(30);

    // ---- get_lineage: the lineage screen's permission on every product shown ----

    [Fact]
    public async Task Lineage_shows_only_products_and_tables_the_lineage_screen_would()
    {
        var rig = await MakeAsync();
        var readable = new ProductDB { CompanyId = Company, Name = "factory-test readable asset", Kit = "asset", Status = "active", OwnerId = 1, RepositoryId = "t_mine" };
        var noLineage = new ProductDB { CompanyId = Company, Name = "factory-test ontology-only asset", Kit = "asset", Status = "active", OwnerId = 1 };
        var foreign = new ProductDB { CompanyId = Other, Name = "factory-test other company asset", Kit = "asset", Status = "active", OwnerId = 1 };
        var foreignTable = new ProductDB { CompanyId = Company, Name = "factory-test asset on a foreign table", Kit = "asset", Status = "active", OwnerId = 1, RepositoryId = "Table/t_foreign" };
        rig.Db.Products.AddRange(readable, noLineage, foreign, foreignTable);
        await rig.Db.SaveChangesAsync();
        var root = new ProductDB { CompanyId = Company, Name = "factory-test 360", Kit = "360", Status = "active", OwnerId = 1, Assets = new() { readable.Id, noLineage.Id, foreign.Id, foreignTable.Id } };
        rig.Db.Products.Add(root);
        await rig.Db.SaveChangesAsync();
        rig.Tools.CompanyTables.Add("t_mine");
        rig.Tools.TableNames["t_mine"] = "db.public.factory_mine";
        rig.Tools.TableNames["t_foreign"] = "db.public.factory_foreign_secret";
        // the asset's ontology is readable, its lineage is not: the lineage screen's rule decides
        rig.Gate.Product = (id, key) => !(id == noLineage.Id && key == AgentToolService.LineageReadKey);

        var r = await Call(rig, "get_lineage", new { product_id = root.Id, depth = 3 });
        r.Ok.Should().BeTrue(r.Message);
        var text = JsonSerializer.Serialize(r.Value);
        text.Should().Contain("factory-test readable asset").And.Contain("db.public.factory_mine").And.Contain("factory-test asset on a foreign table");
        text.Should().NotContain("ontology-only asset").And.NotContain("other company asset").And.NotContain("factory_foreign_secret");
        var nodes = JsonSerializer.SerializeToElement(r.Value).GetProperty("nodes").EnumerateArray().ToList();
        nodes.Count(n => n.TryGetProperty("restricted", out var x) && x.GetBoolean()).Should().Be(3); // the two products and the foreign table
    }

    [Fact]
    public async Task Lineage_of_a_product_whose_lineage_the_role_cannot_read_is_refused()
    {
        var rig = await MakeAsync();
        rig.Gate.Product = (_, key) => key != AgentToolService.LineageReadKey;
        var r = await Call(rig, "get_lineage", new { product_id = rig.Product });
        (r.Code, r.Result).Should().Be(("not_permitted", "denied"));
    }

    [Theory]
    [InlineData(5000, 200)]   // many very long names: truncating each to 64 characters is not enough
    [InlineData(10, 100000)]  // a few enormous names: truncating is enough
    public void Column_names_alone_never_push_the_answer_over_the_byte_cap(int count, int nameLength)
    {
        var names = Enumerable.Range(0, count).Select(i => i.ToString() + new string('c', nameLength));
        var budget = new AgentQueryBudget();
        budget.Start(names);
        budget.Done.Should().BeTrue();
        budget.Truncated.Should().BeTrue();
        AgentToolCaps.Bytes(budget.Answer(budget.Rows)).Should().BeLessThanOrEqualTo(budget.MaxBytes);
    }

    // ---- the Tools panel: the Agents page's rule ----

    private sealed class Me : ICurrentUserContext
    {
        public long UserId { get; set; } = 1;
        public long CompanyId { get; set; } = 1;
        public long RoleId => 9;
    }

    private static async Task<AgentToolsController> PanelAsync(params string[] scopes)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Roles.Add(new RoleDB { Id = 2, CompanyId = 1, Name = "Agent · Reader", Status = "active", Note = "", Scopes = new() { ["products"] = new() { "productQuery" } } });
        db.Users.Add(new UserDB { Id = 20, CompanyId = 1, Name = "factory-test reader (AI agent)", Email = "a20@factory-test.local", Kind = "service", Status = "active", RoleId = 2 });
        db.Users.Add(new UserDB { Id = 21, CompanyId = 1, Name = "factory-test integration", Email = "i21@factory-test.local", Kind = "service", Status = "active", RoleId = 2 });
        db.Users.Add(new UserDB { Id = 22, CompanyId = 2, Name = "factory-test elsewhere (AI agent)", Email = "a22@factory-test.local", Kind = "service", Status = "active", RoleId = 2 });
        db.Users.Add(new UserDB { Id = 23, CompanyId = 1, Name = "factory-test retired (AI agent)", Email = "a23@factory-test.local", Kind = "service", Status = "deleted", RoleId = 2 });
        await db.SaveChangesAsync();
        return new AgentToolsController(db, new Me())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(scopes.Select(s => new Claim("scope", s)), "test")) },
            },
        };
    }

    [Theory]
    [InlineData]
    [InlineData("products:productQuery", "workiq:workiqAccess")]
    [InlineData("roles:roleUpdate")] // can change roles, but the Agents page still needs to list users or roles
    public async Task The_tools_panel_is_refused_to_people_who_cannot_see_agents(params string[] scopes)
    {
        var panel = await PanelAsync(scopes);
        var res = await panel.ForAgent(20, default);
        res.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(403);
        AgentRules.CanViewAgents(panel.User).Should().BeFalse();
    }

    [Theory]
    [InlineData("users:usersList")]
    [InlineData("roles:rolesList")]
    public async Task The_tools_panel_follows_the_agents_page_and_shows_only_this_companys_agents(string scope)
    {
        var panel = await PanelAsync(scope);
        (await panel.ForAgent(20, default)).Should().BeOfType<OkObjectResult>();
        (await panel.ForAgent(21, default)).Should().BeOfType<NotFoundObjectResult>("an integration is not an agent");
        (await panel.ForAgent(22, default)).Should().BeOfType<NotFoundObjectResult>("another company's agent");
        (await panel.ForAgent(23, default)).Should().BeOfType<NotFoundObjectResult>("a deleted agent");
    }

    [Fact]
    public void The_agents_page_and_the_tools_panel_use_the_same_rule()
    {
        Code("Controllers", "AgentsController.cs").Should().Contain("CanView => AgentRules.CanViewAgents(User)");
        Code("Controllers", "AgentToolsController.cs").Should().Contain("AgentRules.CanViewAgents(User)");
    }

    // ---- REST: every call leaves an audit row ----

    private static async Task<(OntologyMcpController Mcp, AppDbContext Db)> RestAsync()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions()));
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddScoped<AccessEventLog>();
        services.AddSingleton<IResourceAccessEvaluator>(new Gate());
        services.AddSingleton<ICurrentUserContext>(new Ctx());
        services.AddScoped<AgentToolService>();
        var sp = services.BuildServiceProvider();
        var db = sp.GetRequiredService<AppDbContext>();
        db.Users.Add(new UserDB { Id = Tempo, CompanyId = Company, RoleId = 2, Name = "factory-test Tempo (AI agent)", Email = "t@factory-test.local", Kind = "service", Status = "active" });
        db.Products.Add(new ProductDB { CompanyId = Company, Name = "factory-test sales", Kit = "asset", Status = "active", OwnerId = 1 });
        await db.SaveChangesAsync();
        AgentToolService.ResetRate(Tempo);
        var mcp = new OntologyMcpController(null!, null!, null!, null!, null!, db, new Ctx())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Agent, RequestServices = sp } },
        };
        return (mcp, db);
    }

    private static string? CodeOf(JsonObject result) =>
        JsonNode.Parse(result["content"]![0]!["text"]!.GetValue<string>())?["code"]?.GetValue<string>();

    [Fact]
    public async Task An_unknown_tool_over_rest_is_refused_and_audited()
    {
        var (mcp, db) = await RestAsync();
        var r = await mcp.InvokeToolAsync("factory_test_no_such_tool; drop", JsonSerializer.SerializeToElement(new { }), default);
        r["isError"]!.GetValue<bool>().Should().BeTrue();
        CodeOf(r).Should().Be("not_found");
        var row = await db.AccessEvents.SingleAsync();
        (row.Action, row.Allowed, row.Via).Should().Be(("mcp.factory_test_no_such_tooldrop", false, "not_found"));
        row.Detail.Should().Be("code=not_found");
    }

    [Fact]
    public async Task Arguments_that_are_not_an_object_are_refused_as_invalid_input_and_audited()
    {
        var (mcp, db) = await RestAsync();
        var r = await mcp.InvokeToolAsync("describe_ontology", JsonSerializer.SerializeToElement(new[] { 1, 2 }), default);
        CodeOf(r).Should().Be("invalid_input");
        var row = await db.AccessEvents.SingleAsync();
        (row.Action, row.Allowed, row.Via).Should().Be(("mcp.describe_ontology", false, "failed"));
    }

    [Fact]
    public async Task A_malformed_call_to_an_existing_tool_over_rest_is_audited_as_failed()
    {
        var (mcp, db) = await RestAsync();
        var r = await mcp.InvokeToolAsync("describe_ontology", JsonSerializer.SerializeToElement(new { }), default); // no product_id
        CodeOf(r).Should().Be("invalid_input");
        var rows = await db.AccessEvents.Where(e => e.Action == "mcp.describe_ontology").ToListAsync();
        rows.Should().Contain(e => !e.Allowed && e.Via == "failed" && e.Detail == "code=invalid_input");
    }

    [Fact]
    public async Task Inside_an_agents_action_the_malformed_calls_row_is_marked_failed()
    {
        var (mcp, _) = await RestAsync();
        var scope = AgentActionScope.Begin(new AgentActionScope { UserId = Tempo, CompanyId = Company, Action = "agenttools.call", Kind = "mcp" });
        List<AccessEventDb> rows;
        try
        {
            var r = await mcp.InvokeToolAsync("describe_ontology", JsonSerializer.SerializeToElement(new { }), default);
            CodeOf(r).Should().Be("invalid_input");
        }
        finally { rows = scope.Close(null, () => new AccessEventDb { CompanyId = Company, UserId = Tempo }); }
        rows.Should().ContainSingle(e => e.Action == "mcp.describe_ontology").Which.Allowed.Should().BeFalse();
        rows.Single(e => e.Action == "mcp.describe_ontology").Via.Should().Be("failed");
    }

    [Fact]
    public async Task A_cross_module_tool_with_missing_arguments_over_rest_is_audited_once_with_its_code()
    {
        var (mcp, db) = await RestAsync();
        var r = await mcp.InvokeToolAsync("run_query", default, default); // no body at all
        CodeOf(r).Should().Be("invalid_input");
        var row = await db.AccessEvents.SingleAsync();
        (row.Action, row.Allowed, row.Via).Should().Be(("mcp.run_query", false, "failed"));
        row.Detail.Should().StartWith("code=invalid_input");
    }

    // ---- error codes: one list, complete, classified one way ----

    [Fact]
    public void Every_code_a_call_can_answer_is_in_the_published_list()
    {
        var found = new HashSet<string>();
        var token = new Regex(@"""([a-z]+(?:_[a-z]+)*)""");
        foreach (var file in new[] { Code("Services", "Mcp", "AgentToolService.cs"), Code("Services", "Mcp", "AgentToolCaps.cs") })
            foreach (var line in file.Split('\n'))
            {
                if (line.Contains("AgentToolException(") || line.Contains("AgentToolOutcome(null, \""))
                    foreach (Match m in token.Matches(line)) found.Add(m.Groups[1].Value);
                foreach (Match m in Regex.Matches(line, @"\bnew\(""([a-z_]+)"", ")) found.Add(m.Groups[1].Value);
                foreach (Match m in Regex.Matches(line, @"(?:\d{3}|>= 500|_) => ""([a-z_]+)""")) found.Add(m.Groups[1].Value);
            }
        var mcp = Code("Controllers", "OntologyMcpController.cs");
        foreach (Match m in Regex.Matches(mcp, @"code = ""([a-z_]+)""|RefusedUnrunAsync\(name, ""([a-z_]+)""|MarkFailedAsync\(name, ""([a-z_]+)"""))
            found.Add(m.Groups.Values.Skip(1).First(g => g.Success).Value);

        found.Should().Contain(new[] { "failed", "internal_error", "timeout", "cap_exceeded", "write_not_allowed", "invalid_query", "not_a_member", "rate_limited", "unavailable" });
        found.Except(AgentToolCatalogue.ErrorCodes.Keys).Should().BeEmpty("the API reference lists every code a call can answer");
    }

    [Fact]
    public void Every_code_has_an_error_status_and_one_audit_result()
    {
        foreach (var (code, status) in AgentToolCatalogue.ErrorCodes)
        {
            status.Should().BeGreaterThanOrEqualTo(400, code);
            var result = AgentToolCatalogue.ResultOf(code);
            result.Should().BeOneOf("denied", "failed");
            new AgentToolOutcome(null, code, "x", "code=" + code).Result.Should().Be(result);
            // refusals are the caller's (4xx); a 5xx is never called a refusal
            if (result == "denied") status.Should().BeLessThan(500, code);
        }
        AgentToolCatalogue.DeniedCodes.Should().BeSubsetOf(AgentToolCatalogue.ErrorCodes.Keys);
        AgentToolCatalogue.ResultOf("cap_exceeded").Should().Be("denied");
        AgentToolCatalogue.ResultOf("internal_error").Should().Be("failed");
        AgentToolCatalogue.ErrorCodes["internal_error"].Should().Be(500);
        new AgentToolOutcome(1, "ok", null, "code=ok").Result.Should().Be("allowed");
    }

    // ---- create_document: an existing tool, in the one catalogue ----

    [Fact]
    public void Create_document_is_in_the_one_catalogue_with_its_workiq_permissions()
    {
        var all = OntologyMcpController.AllTools.Select(t => t.Name).ToList();
        all.Should().Contain("create_document").And.Contain("read_document");
        AgentToolCatalogue.IsNew("create_document").Should().BeFalse("it existed before the cross-module tools and stays unchanged");
        var meta = AgentToolCatalogue.MetaFor("create_document");
        (meta.Module, meta.Write).Should().Be(("WorkIQ", true));
        meta.Scopes.Should().BeEquivalentTo(new[] { "workiq:workiqAccess", "workiq:workiqFileCreate" });
    }

    private static string Code(params string[] parts)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "backend", "ValuePulse.Backend"))) d = d.Parent;
        d.Should().NotBeNull("the tests run inside the repository");
        return File.ReadAllText(Path.Combine(new[] { d!.FullName, "backend", "ValuePulse.Backend" }.Concat(parts).ToArray()));
    }
}
