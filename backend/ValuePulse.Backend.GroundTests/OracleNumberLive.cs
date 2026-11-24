using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.Explorer;

namespace GroundTests;

/// <summary>Queries that failed with "Specified cast is not valid" (Oracle NUMBER beyond 28 digits) and CLOB joins. ORANUM_OUT.</summary>
public class OracleNumberLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("ORANUM_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var repo = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Repository.OracleRepository>();
        var log = new List<string>();
        foreach (var (conn, sql) in new[]
        {
            (15L, "SELECT AVG(\"HEIGHT\") AS \"avg_height_cm\" FROM \"EUROPEAN_FOOTBALL_2\".\"PLAYER\""),
            (15L, "SELECT COALESCE(SUM(CASE WHEN \"HEIGHT\" >= 185 THEN 1 ELSE 0 END), 0) / NULLIF(COUNT(\"HEIGHT\"), 0) AS \"tall_player_share\" FROM \"EUROPEAN_FOOTBALL_2\".\"PLAYER\""),
            (18L, "SELECT DBMS_LOB.SUBSTR(b.\"BOND_TYPE\", 4000, 1) AS bond_type FROM \"TOXICOLOGY\".\"CONNECTED\" c JOIN \"TOXICOLOGY\".\"BOND\" b ON DBMS_LOB.SUBSTR(c.\"BOND_ID\", 4000, 1) = DBMS_LOB.SUBSTR(b.\"BOND_ID\", 4000, 1) WHERE DBMS_LOB.SUBSTR(c.\"ATOM_ID\", 4000, 1) = 'TR004_8' AND DBMS_LOB.SUBSTR(c.\"ATOM_ID2\", 4000, 1) = 'TR004_20'"),
        })
        {
            var connection = await db.Connections.FirstAsync(c => c.Id == conn);
            var q = await repo.ExecuteOracleQueryAsync(connection, new QueryRequestModel { Input = sql, Dialect = "oracle", Limit = 1000 }, CancellationToken.None);
            log.Add($"{(q.Success ? "OK " : "ERR")} {string.Join(" | ", q.Output?.Rows?.Data?.Take(2).Select(r => string.Join(",", r)) ?? new List<string>())} {q.ErrorMessage}");
        }
        File.WriteAllLines(outPath, log);
    }
}
