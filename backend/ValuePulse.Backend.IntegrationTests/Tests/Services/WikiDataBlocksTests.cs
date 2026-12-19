using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Services.Wiki;
using ValuePulse.Backend.Models.API.Query;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Wiki data blocks run as the viewer: the owner (who may query the table) gets rows, a person with no grant (Bea, user 13)
/// gets a "no-access" result that holds no rows, columns, counts or source name, and a deleted source says so.
/// </summary>
public class WikiDataBlocksTests
{
    private const long Co = 1, Owner = 1, Bea = 13;

    /// <summary>The table guard as a person without a grant sees it: Bea is refused, everyone else may query.</summary>
    private sealed class Guard : ITableAccessGuard
    {
        public Task<string?> DenyReasonAsync(string tableKey, string permissionKey, ClaimsPrincipal user, CancellationToken ct = default) =>
            Task.FromResult<string?>(user.FindFirstValue(ClaimTypes.NameIdentifier) == Bea.ToString() ? "You don't have technical access to this table." : null);
        public Task<HashSet<string>> HiddenTableKeysAsync(ClaimsPrincipal user, CancellationToken ct = default) => Task.FromResult(new HashSet<string>());
    }

    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private int _reads;

    private static ClaimsPrincipal As(long id) => new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()) }, "test"));

    private Task<(string Name, QueryResultTable Result)?> Read(string table, int limit)
    {
        _reads++;
        if (table == "gone") return Task.FromResult<(string, QueryResultTable)?>(null);
        var t = new QueryResultTable();
        t.Columns.Add(new QueryResultColumn { Name = "region", Type = "text" });
        t.Columns.Add(new QueryResultColumn { Name = "revenue", Type = "number" });
        for (var i = 0; i < limit + 5; i++) t.Rows.Add(new List<object> { "r" + i, i * 10 });
        return Task.FromResult<(string, QueryResultTable)?>(("factory-test sales", t));
    }

    private async Task<JsonElement> Run(long who, string? table, string display = "table", long? product = null)
    {
        var o = await WikiDataBlocks.RunAsync(_db, null!, new Guard(), Read, t => Task.FromResult(t != "gone"), As(who), Co,
            new WikiDataBlockPayload { Table = table, Display = display, Product = product }, default);
        return JsonSerializer.SerializeToElement(o);
    }

    [Fact]
    public async Task The_owner_gets_rows_capped_with_an_as_of_time_and_an_explorer_link()
    {
        var r = await Run(Owner, "t1");
        Assert.Equal("ok", r.GetProperty("status").GetString());
        Assert.Equal(WikiDataBlocks.RowCap, r.GetProperty("rows").GetArrayLength());
        Assert.True(r.GetProperty("truncated").GetBoolean());
        Assert.Equal(2, r.GetProperty("columns").GetArrayLength());
        Assert.Contains("entity=t1", r.GetProperty("explorer").GetString());
        Assert.True(r.TryGetProperty("asOf", out _));
    }

    [Fact]
    public async Task A_person_without_a_grant_gets_no_rows_no_columns_and_no_name_and_the_data_is_never_read()
    {
        var r = await Run(Bea, "t1", "chart");
        Assert.Equal("no-access", r.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("message").GetString()));
        // nothing but the status and the notice: no rows, columns, counts, title or table key
        Assert.Equal(new[] { "message", "status" }, r.EnumerateObject().Select(x => x.Name).OrderBy(x => x).ToArray());
        Assert.Equal(0, _reads);
    }

    [Fact]
    public async Task A_deleted_table_or_product_is_reported_as_deleted()
    {
        Assert.Equal("deleted", (await Run(Owner, "gone")).GetProperty("status").GetString());
        Assert.Equal("deleted", (await Run(Owner, null)).GetProperty("status").GetString());
        Assert.Equal("deleted", (await Run(Owner, "t1", product: 4040)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task An_unknown_display_is_refused()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => Run(Owner, "t1", "pie"));
    }
}
