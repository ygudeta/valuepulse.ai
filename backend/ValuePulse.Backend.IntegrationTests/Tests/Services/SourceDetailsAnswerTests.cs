using System.Security.Claims;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Catalog;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// A15, made deterministic: "What is the description and what are the tags of the table X? Say where they come from."
/// in a product chat is answered from what the catalog sync stored for X, marked From source, without a routing model
/// or the SQL engine; and only for an asker who may read the table (through the product or the table itself).
/// </summary>
public class SourceDetailsAnswerTests
{
    private const string Question = "What is the description and what are the tags of the table REVENUE_BY_SEGMENT? Say where they come from.";
    private const string Desc = "factory-test: orders placed on the web shop, one row per order.";

    private static AppDbContext Db()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("source-answer-" + Guid.NewGuid()).Options);
        var at = new DateTime(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc);
        SourceDetailDb D(long co, string table, string kind, string name, string value) => new()
        {
            CompanyId = co, ConnectionId = 42, Platform = "snowflake", TableKey = table, SchemaName = "ACME_SALES", TableName = "REVENUE_BY_SEGMENT",
            Kind = kind, Name = name, Value = value, ValueHash = SourceCatalogSyncService.Hash(value), SyncedAt = at, AppliedText = kind == "description" ? value : null,
        };
        db.SourceDetails.AddRange(
            D(1, "t1", "description", "description", Desc),
            D(1, "t1", "tag", "factory-test-tier", "gold"),
            D(1, "t1", "tag", "factory-test-pii", "no"),
            D(1, "t1", "owner", "owner", "factory-test data team"),
            D(1, "t1", "grant", "factory-test-analysts", "SELECT"),
            // the same table key in another company: never read for company 1
            D(2, "t1", "description", "description", "other company's text"));
        db.SaveChanges();
        return db;
    }

    private static List<TableEmbeddingDto> Scope(params (string Key, string Name)[] tables) => tables.Select(t => new TableEmbeddingDto
    {
        TableVertex = new TableVertex { Key = t.Key, Id = "Table/" + t.Key, Name = t.Name, FullName = "VALUEPULSE_DEV.ACME_SALES." + t.Name, Summary = Desc },
    }).ToList();

    private static Func<string, CancellationToken, Task<bool>> Allow(List<string>? asked = null) => (k, _) => { asked?.Add(k); return Task.FromResult(true); };
    private static readonly Func<string, CancellationToken, Task<bool>> Deny = (_, _) => Task.FromResult(false);

    [Fact]
    public async Task The_A15_question_is_answered_with_the_synced_description_and_tags_marked_From_source()
    {
        var asked = new List<string>();
        var r = await SourceDetailsAnswer.TryAnswerAsync(Db(), 1, Question, Scope(("t1", "REVENUE_BY_SEGMENT"), ("t2", "ORDERS")), Allow(asked));

        r.Should().NotBeNull();
        r!.Denied.Should().BeFalse();
        r.Html.Should().Contain(Desc).And.Contain("factory-test-pii=no, factory-test-tier=gold").And.Contain("From source (Snowflake, synced 2026-12-19)");
        r.Html.Should().NotContain("factory-test data team", "the owner wasn't asked for").And.NotContain("factory-test-analysts", "source grants are never put in an answer");
        r.Html.Should().NotContain("other company's text");
        asked.Should().Equal("t1");
    }

    [Fact]
    public async Task A_table_the_asker_may_not_read_gets_a_refusal_with_none_of_its_details()
    {
        var r = await SourceDetailsAnswer.TryAnswerAsync(Db(), 1, Question, Scope(("t1", "REVENUE_BY_SEGMENT")), Deny);

        r.Should().NotBeNull();
        r!.Denied.Should().BeTrue();
        r.Html.Should().NotContain(Desc).And.NotContain("gold").And.NotContain("factory-test").And.NotContain("From source");
    }

    [Fact]
    public async Task The_owner_is_named_only_when_asked_for()
    {
        var r = await SourceDetailsAnswer.TryAnswerAsync(Db(), 1, "Who owns REVENUE_BY_SEGMENT and what are its tags?", Scope(("t1", "REVENUE_BY_SEGMENT")), Allow());
        r!.Html.Should().Contain("<b>Owner</b>").And.Contain("factory-test data team").And.NotContain("factory-test-analysts");
    }

    [Fact]
    public async Task Other_questions_and_unsynced_or_out_of_scope_tables_go_the_usual_way()
    {
        var scope = Scope(("t1", "REVENUE_BY_SEGMENT"), ("t2", "ORDERS"));
        // a data question
        (await SourceDetailsAnswer.TryAnswerAsync(Db(), 1, "What is the total revenue by segment in REVENUE_BY_SEGMENT?", scope, Allow())).Should().BeNull();
        // a table with nothing synced
        (await SourceDetailsAnswer.TryAnswerAsync(Db(), 1, "What are the tags of the table ORDERS?", scope, Allow())).Should().BeNull();
        // a table that isn't in the chat's scope is never looked up
        (await SourceDetailsAnswer.TryAnswerAsync(Db(), 1, Question, Scope(("t2", "ORDERS")), Allow())).Should().BeNull();
        // two tables in scope and none named
        (await SourceDetailsAnswer.TryAnswerAsync(Db(), 1, "What is the description of the table?", scope, Allow())).Should().BeNull();
        // another company's rows for the same key are not this company's
        (await SourceDetailsAnswer.TryAnswerAsync(Db(), 3, Question, Scope(("t1", "REVENUE_BY_SEGMENT")), Allow())).Should().BeNull();
    }

    [Fact]
    public async Task With_one_table_in_scope_the_table_names_it()
    {
        var r = await SourceDetailsAnswer.TryAnswerAsync(Db(), 1, "What is the description of this table?", Scope(("t1", "REVENUE_BY_SEGMENT")), Allow());
        r!.Html.Should().Contain(Desc);
    }

    [Fact]
    public async Task A_persons_own_description_on_the_page_is_shown_as_kept_beside_the_source()
    {
        var scope = Scope(("t1", "REVENUE_BY_SEGMENT"));
        scope[0].TableVertex.Summary = "Written by a steward.";
        var r = await SourceDetailsAnswer.TryAnswerAsync(Db(), 1, Question, scope, Allow());
        r!.Html.Should().Contain(Desc).And.Contain("a person wrote, which is kept: Written by a steward.");
    }

    [Theory]
    [InlineData(Question, SourceDetailsAnswer.Wants.Description | SourceDetailsAnswer.Wants.Tags)]
    [InlineData("Which tags does REVENUE_BY_SEGMENT have?", SourceDetailsAnswer.Wants.Tags)]
    [InlineData("who owns REVENUE_BY_SEGMENT", SourceDetailsAnswer.Wants.Owner)]
    [InlineData("Show total revenue per segment", SourceDetailsAnswer.Wants.None)]
    [InlineData("How many orders per tag?", SourceDetailsAnswer.Wants.None)]
    [InlineData("Describe the REVENUE_BY_SEGMENT table", SourceDetailsAnswer.Wants.None)]
    public void Recognises_questions_about_catalog_details(string q, SourceDetailsAnswer.Wants expected) =>
        SourceDetailsAnswer.Asks(q).Should().Be(expected);

    // ---- the read rule the chat uses: the chat's product, or the table itself ----

    private sealed class Products : IResourceAccessEvaluator
    {
        public bool Allowed; public readonly List<(long, string)> Asked = new();
        public Task<bool> HasProductPermissionAsync(long productId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) { Asked.Add((productId, permissionKey)); return Task.FromResult(Allowed); }
        public Task<bool> HasExplorerPermissionAsync(long explorerId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasWorkflowPermissionAsync(long workflowId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasConnectionPermissionAsync(long connectionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasJobPermissionAsync(long jobExecutionId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasRepositoryPermissionAsync(string repositoryResourceId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasBiBoardPermissionAsync(string boardId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasUserDelegatePermissionAsync(long userId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> HasRoleDelegatePermissionAsync(long roleId, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>>> EvaluatePermissionsForManyAsync(string resourceKind, IReadOnlyCollection<string> resourceIds, IReadOnlyCollection<string> permissionKeys, ClaimsPrincipal user, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Tables : ITableAccessGuard
    {
        public string? Deny; public readonly List<(string, string)> Asked = new();
        public Task<string?> DenyReasonAsync(string tableKey, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) { Asked.Add((tableKey, permissionKey)); return Task.FromResult(Deny); }
        public Task<HashSet<string>> HiddenTableKeysAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(new HashSet<string>());
    }

    [Fact]
    public async Task Read_rule_a_denied_table_in_a_product_the_asker_cannot_read_shows_nothing()
    {
        var products = new Products { Allowed = false };
        var tables = new Tables { Deny = "You don't have technical access to this table." };
        var check = SourceDetailsAnswer.ReadCheck(products, tables, 7, new ClaimsPrincipal());

        var r = await SourceDetailsAnswer.TryAnswerAsync(Db(), 1, Question, Scope(("t1", "REVENUE_BY_SEGMENT")), check);

        r!.Denied.Should().BeTrue();
        r.Html.Should().NotContain(Desc).And.NotContain("gold");
        products.Asked.Should().Equal((7L, "productDetailsRead"));
        tables.Asked.Should().Equal(("t1", "repositoryDetailsRead"));
    }

    [Fact]
    public async Task Read_rule_the_chats_product_or_the_table_itself_lets_the_asker_read()
    {
        var viaProduct = SourceDetailsAnswer.ReadCheck(new Products { Allowed = true }, new Tables { Deny = "no" }, 7, new ClaimsPrincipal());
        (await viaProduct("t1", CancellationToken.None)).Should().BeTrue();

        var viaTable = SourceDetailsAnswer.ReadCheck(new Products { Allowed = false }, new Tables { Deny = null }, 7, new ClaimsPrincipal());
        (await viaTable("t1", CancellationToken.None)).Should().BeTrue();

        // no product on the chat: only the table's own rule counts
        var products = new Products { Allowed = true };
        var noProduct = SourceDetailsAnswer.ReadCheck(products, new Tables { Deny = "no" }, null, new ClaimsPrincipal());
        (await noProduct("t1", CancellationToken.None)).Should().BeFalse();
        products.Asked.Should().BeEmpty();
    }
}
