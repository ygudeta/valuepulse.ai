using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.IntegrationTests.Infrastructure;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Query;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Services;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>
/// Diagnostic test that reproduces the POST /repository/{id}/query 500 error
/// by calling the service layer directly, bypassing the controller's catch
/// block so the FULL exception (type, message, inner exceptions, stack trace)
/// is surfaced.
/// </summary>
[Collection("Integration")]
public class RepositoryQueryDebugTests : IClassFixture<TestWebFactory>
{
    private readonly TestWebFactory _factory;

    public RepositoryQueryDebugTests(TestWebFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Debug_ExecuteQuery_FullError_ForTargetTable()
    {
        // ── Arrange: the exact failing request ────────────────────────────────
        const string tableId = "wEm5PYi9Bw_oE3WHUEAl9PO56maX2YFRfJv82jEaWe4";
        var payload = new QueryRequestModel
        {
            Input = "SELECT * from jgr-lakehouse-dev.russell-silver.cleaned_vehicle_locations;",
            Limit = 100
        };

        // ── Resolve the real services from the live DI container ──────────────
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var repoService = sp.GetRequiredService<RepositoryService>();
        var arango = sp.GetRequiredService<ArangoGraphService>();

        // Step 1: Resolve the connection from Arango so we can see WHICH
        // platform the table actually belongs to (proves routing is correct).
        Console.WriteLine("=== STEP 1: Resolve connection from Arango ===");
        var dbVertex = await arango.GetDatabaseByTableIdAsync("Table/" + tableId);
        Console.WriteLine($"DatabaseVertex Id        : {dbVertex?.Id}");
        Console.WriteLine($"DatabaseVertex Name      : {dbVertex?.Name}");
        Console.WriteLine($"DatabaseVertex ConnectionId: {dbVertex?.ConnectionId}");

        if (dbVertex?.ConnectionId == null)
        {
            Console.WriteLine(">>> No connection linked to this table in Arango. That IS the bug.");
            return;
        }

        // Load the connection row to confirm the PlatformName that drives routing
        var context = sp.GetRequiredService<AppDbContext>();
        var connection = await context.Connections.FindAsync(long.Parse(dbVertex.ConnectionId));
        Console.WriteLine($"Connection Id           : {connection?.Id}");
        Console.WriteLine($"Connection PlatformName : {connection?.PlatformName}");
        Console.WriteLine($"Connection Name         : {connection?.Name}");
        Console.WriteLine();

        // Step 2: Call the service directly. This bypasses the controller's
        // catch (which only returns ex.Message) so we get the full error chain.
        Console.WriteLine("=== STEP 2: Execute query via RepositoryService ===");
        try
        {
            var result = await repoService.ExecuteQueryAsync(tableId, payload);
            Console.WriteLine(">>> SUCCESS");

            var output = result?.Output;
            var columns = output?.Columns ?? new List<QueryResultColumn>();
            var rows = output?.Rows ?? new List<List<object>>();

            Console.WriteLine($"Columns: {columns.Count}  |  Rows: {rows.Count}");
            Console.WriteLine();

            // Print column headers
            if (columns.Count > 0)
            {
                var headers = columns.Select(c => c.Name ?? c.Type ?? "??");
                Console.WriteLine(string.Join(" | ", headers));
                Console.WriteLine(new string('-', 120));
            }

            // Print top 10 rows
            var maxRows = Math.Min(10, rows.Count);
            for (var r = 0; r < maxRows; r++)
            {
                var row = rows[r];
                var cells = row.Select(cell => cell?.ToString() ?? "NULL").ToList();
                Console.WriteLine(string.Join(" | ", cells));
            }

            if (rows.Count > 10)
                Console.WriteLine($"... ({rows.Count - 10} more rows)");
        }
        catch (Exception ex)
        {
            // Walk the ENTIRE exception chain and dump everything.
            Console.WriteLine(">>> FAILED — full exception chain:");
            var depth = 0;
            for (var e = ex; e != null; e = e.InnerException)
            {
                var indent = new string(' ', depth * 2);
                Console.WriteLine($"{indent}[{depth}] {e.GetType().FullName}");
                Console.WriteLine($"{indent}    Message: {e.Message}");
                if (e.StackTrace != null)
                    Console.WriteLine($"{indent}    StackTrace:\n{Indent(e.StackTrace, depth * 4 + 8)}");
                depth++;
                if (depth > 10) break;
            }

            // Surface Refit / API errors that hide detail in Data dictionary
            foreach (System.Collections.DictionaryEntry de in ex.Data)
                Console.WriteLine($"    Data[{de.Key}] = {de.Value}");

            // Fail the test so the runner shows the output prominently
            throw;
        }
    }

    private static string Indent(string text, int spaces)
    {
        var pad = new string(' ', spaces);
        return string.Join("\n", text.Split('\n').Select(l => pad + l.TrimEnd()));
    }
}
