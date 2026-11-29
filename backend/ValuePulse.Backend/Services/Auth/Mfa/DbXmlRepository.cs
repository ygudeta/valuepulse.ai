using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Auth.Mfa;

/// <summary>
/// Keeps the Data Protection key ring in Postgres, so sign-in cookies, connector tokens and authenticator secrets
/// survive restarts and work on every instance. The first time the table is empty, keys from the machine's key folder
/// (<c>DataProtection:ImportFrom</c>, default ~/.aspnet/DataProtection-Keys) are copied in, so data already
/// encrypted with them stays readable.
/// </summary>
public sealed class DbXmlRepository : IXmlRepository
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IConfiguration _cfg;
    private readonly ILogger<DbXmlRepository> _log;
    private readonly object _gate = new();

    public DbXmlRepository(IServiceScopeFactory scopes, IConfiguration cfg, ILogger<DbXmlRepository> log)
    {
        _scopes = scopes;
        _cfg = cfg;
        _log = log;
    }

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        lock (_gate)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = db.DataProtectionKeys.AsNoTracking().ToList();
            if (rows.Count == 0) rows = Import(db);
            return rows.Select(r => XElement.Parse(r.Xml)).ToList();
        }
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        lock (_gate)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.DataProtectionKeys.Add(new DataProtectionKeyDB { FriendlyName = friendlyName, Xml = element.ToString(SaveOptions.DisableFormatting) });
            db.SaveChanges();
        }
    }

    private List<DataProtectionKeyDB> Import(AppDbContext db)
    {
        var dir = _cfg["DataProtection:ImportFrom"];
        if (string.IsNullOrWhiteSpace(dir))
            dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aspnet", "DataProtection-Keys");
        if (!Directory.Exists(dir)) return new();
        var rows = Directory.GetFiles(dir, "*.xml")
            .Select(f => new DataProtectionKeyDB { FriendlyName = Path.GetFileNameWithoutExtension(f), Xml = XElement.Load(f).ToString(SaveOptions.DisableFormatting) })
            .ToList();
        if (rows.Count == 0) return rows;
        db.DataProtectionKeys.AddRange(rows);
        db.SaveChanges();
        _log.LogInformation("Data Protection: imported {Count} key(s) from the local key folder into the database", rows.Count);
        return rows;
    }
}
