using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.API.Services.AiModels;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.AIModels;
using ValuePulse.Backend.Models.API.Resources;
using ValuePulse.Backend.Models.API.Settings;

namespace GroundTests;

/// <summary>
/// Company 2: AI default → local gpt-oss:20b (Ollama); create the four local database connections (each queues its
/// metadata extraction on the running backend). Runs when LDB_OUT is set; secrets come from LDB_* env vars.
/// </summary>
public class LocalDbSetupLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("LDB_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var log = new List<string>();

        // metadata is generated with the platform default (Claude through Anthropic): no company override
        var r = await sp.GetRequiredService<IAiModelSelectionResolver>().ResolveChatAsync(new AiModelRequestContext { CompanyId = 2, ComponentId = "table-description-generator" });
        log.Add($"AI model for metadata → {r.ProviderId} {r.ModelId}");

        var db = sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var specs = new[]
        {
            ("Local PostgreSQL – Hospital Ops", "postgresql", "127.0.0.1", 5434, "appdb", "appuser", Environment.GetEnvironmentVariable("LDB_PG")!),
            ("Local MySQL – Cyber Ops", "mysql", "127.0.0.1", 3307, "cyber_ops", "appuser", Environment.GetEnvironmentVariable("LDB_MY")!),
            ("Local SQL Server – Airport Ops", "mssql", "127.0.0.1", 1433, "appdb", "appuser", Environment.GetEnvironmentVariable("LDB_MS")!),
            ("Local Oracle – Manufacturing Ops", "oracledb", "127.0.0.1", 1521, "FREEPDB1", "appuser", Environment.GetEnvironmentVariable("LDB_OR")!),
        };
        foreach (var (name, platform, host, port, database, user, pass) in specs)
        {
            if (await db.Connections.AnyAsync(c => c.CompanyId == 2 && c.Name == name)) { log.Add($"{name}: already exists"); continue; }
            var controller = ActivatorUtilities.CreateInstance<ConnectionsController>(sp);
            var result = await controller.Create(new ConnectionCreatePayload
            {
                Name = name,
                Status = "active",
                Note = "Local test database (Docker).",
                Platform = platform,
                Resource = new ResourceDetailPost { Host = host, Port = port, Database = database },
                Auth = new ConnectionCreatePayloadAuth { Method = "userpass", Credentials = new Credentials { Username = user, Password = pass } },
            });
            var id = await db.Connections.Where(c => c.CompanyId == 2 && c.Name == name).Select(c => c.Id).FirstOrDefaultAsync();
            log.Add($"{name}: created connection {id} ({(result.Result as ObjectResult)?.StatusCode ?? 200})");
        }
        File.WriteAllLines(outPath, log);
    }
}
