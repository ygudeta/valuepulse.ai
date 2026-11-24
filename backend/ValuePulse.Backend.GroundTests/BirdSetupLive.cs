using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;

namespace GroundTests;

/// <summary>
/// One connection per BIRD dev database on its drawn engine (BIRD_PLAN json: db → postgresql | mysql | mssql | oracledb).
/// Passwords: LDB_PG, LDB_MY, LDB_MS (appuser) and LDB_APP (each Oracle BIRD schema logs in as itself). BIRD_OUT.
/// </summary>
public class BirdSetupLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("BIRD_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var plan = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Environment.GetEnvironmentVariable("BIRD_PLAN")!))!;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var log = new List<string>();
        foreach (var (bird, engine) in plan)
        {
            var label = engine switch { "postgresql" => "PostgreSQL", "mysql" => "MySQL", "mssql" => "SQL Server", _ => "Oracle" };
            var name = $"BIRD · {bird} · {label}";
            if (await db.Connections.AnyAsync(c => c.CompanyId == 2 && c.Name == name)) { log.Add($"{name}: already exists"); continue; }
            var (port, database, user, pass) = engine switch
            {
                "postgresql" => (5434, bird, "appuser", Environment.GetEnvironmentVariable("LDB_PG")!),
                "mysql" => (3307, bird, "appuser", Environment.GetEnvironmentVariable("LDB_MY")!),
                "mssql" => (1433, bird, "appuser", Environment.GetEnvironmentVariable("LDB_MS")!),
                _ => (1521, "FREEPDB1", bird.ToUpperInvariant(), Environment.GetEnvironmentVariable("LDB_APP")!),
            };
            var controller = ActivatorUtilities.CreateInstance<ConnectionsController>(sp);
            var result = await controller.Create(new ConnectionCreatePayload
            {
                Name = name,
                Status = "active",
                Note = $"BIRD benchmark database \"{bird}\" (local Docker {label}).",
                Platform = engine,
                Resource = new ResourceDetailPost { Host = "127.0.0.1", Port = port, Database = database },
                Auth = new ConnectionCreatePayloadAuth { Method = "userpass", Credentials = new Credentials { Username = user, Password = pass } },
            });
            var id = await db.Connections.Where(c => c.CompanyId == 2 && c.Name == name).Select(c => c.Id).FirstOrDefaultAsync();
            log.Add($"{name}: connection {id} ({(result.Result as ObjectResult)?.StatusCode ?? 200})");
        }
        File.WriteAllLines(outPath, log);
    }
}
