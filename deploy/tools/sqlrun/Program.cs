// Runs the SQL read from stdin against SQL Server (connection string in MSSQL_CS) and prints any result rows.
// Used by deploy/scripts/snapshot-dbs.sh for BACKUP DATABASE (the local SQL Server image has no sqlcmd).
using Microsoft.Data.SqlClient;

var cs = Environment.GetEnvironmentVariable("MSSQL_CS") ?? throw new Exception("MSSQL_CS not set");
var sql = Console.In.ReadToEnd();
await using var c = new SqlConnection(cs);
c.InfoMessage += (_, e) => Console.Error.WriteLine(e.Message);
await c.OpenAsync();
foreach (var batch in System.Text.RegularExpressions.Regex.Split(sql, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
{
    if (string.IsNullOrWhiteSpace(batch)) continue;
    await using var cmd = new SqlCommand(batch, c) { CommandTimeout = 3600 };
    await using var r = await cmd.ExecuteReaderAsync();
    do { while (await r.ReadAsync()) Console.WriteLine(string.Join("\t", Enumerable.Range(0, r.FieldCount).Select(i => r.GetValue(i)))); } while (await r.NextResultAsync());
}
