using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ValuePulse.Backend.API.Services.Sandboxes;

public static class SandboxStates
{
    public const string Starting = "Starting";
    public const string Ready = "Ready";
    public const string Stopping = "Stopping";
    public const string Removed = "Removed";
    public const string Failed = "Failed";
    public const string Refused = "Refused";
    public const string Attention = "Needs attention";

    /// <summary>States that hold capacity and count against quotas.</summary>
    public static readonly string[] Live = { Starting, Ready, Stopping };
}

public sealed class SandboxHostDb
{
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public long CompanyId { get; set; }
    public string Name { get; set; } = "";
    public string Provider { get; set; } = "";
    public decimal RatePerHour { get; set; }
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? TestedAt { get; set; }
    public bool? TestOk { get; set; }
    public string? TestMessage { get; set; }
    public decimal CpuCapacity { get; set; }
    public long MemoryMbCapacity { get; set; }
}

public sealed class SandboxAppProcess
{
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
    public int Port { get; set; }
    public string HealthPath { get; set; } = "/";
}

public sealed class SandboxTemplateDb
{
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public long CompanyId { get; set; }
    public string Name { get; set; } = "";
    public Guid HostId { get; set; }
    public string Image { get; set; } = "";
    public decimal Cpu { get; set; }
    public int MemoryMb { get; set; }
    public int DiskMb { get; set; }
    public string Network { get; set; } = "allowlist";
    public string AllowedHosts { get; set; } = "";
    public int IdleMinutes { get; set; }
    public int TimeLimitMinutes { get; set; }
    public string Repository { get; set; } = "";
    public string Branch { get; set; } = "main";
    public string SetupCommands { get; set; } = "";
    /// <summary>JSON list of <see cref="SandboxAppProcess"/>.</summary>
    public string Apps { get; set; } = "[]";
    public string SavePaths { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class SandboxDb
{
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public long CompanyId { get; set; }
    public long AgentId { get; set; }
    public string AgentName { get; set; } = "";
    public long RequestedBy { get; set; }
    public Guid TemplateId { get; set; }
    public string TemplateName { get; set; } = "";
    public Guid HostId { get; set; }
    public string HostName { get; set; } = "";
    public string TaskKey { get; set; } = "";
    public string TaskTitle { get; set; } = "";
    public string Branch { get; set; } = "";
    public string State { get; set; } = SandboxStates.Starting;
    public string? Step { get; set; }
    public string? Reason { get; set; }
    public string? StopReason { get; set; }
    public string? ContainerId { get; set; }
    public string? BaseCommit { get; set; }
    public decimal Cpu { get; set; }
    public int MemoryMb { get; set; }
    public int DiskMb { get; set; }
    public int IdleMinutes { get; set; }
    public int TimeLimitMinutes { get; set; }
    public decimal RatePerHour { get; set; }
    public string SavePaths { get; set; } = "";
    /// <summary>Null, "Recording", or "Waiting" for the host's recorder to be free.</summary>
    public string? RecordingState { get; set; }
    public DateTime? RecordingAskedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? EndedAt { get; set; }
    public DateTime LastActivityAt { get; set; } = DateTime.UtcNow;
}

public sealed class SandboxCommandDb
{
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SandboxId { get; set; }
    public long CompanyId { get; set; }
    public long RequestedBy { get; set; }
    /// <summary>Masked before it is stored.</summary>
    public string Command { get; set; } = "";
    public string Output { get; set; } = "";
    public bool Truncated { get; set; }
    public int? ExitCode { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public long DurationMs { get; set; }
}

public sealed class SandboxFileDb
{
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SandboxId { get; set; }
    public long CompanyId { get; set; }
    /// <summary>"upload", "saved", "patch" or "recording".</summary>
    public string Kind { get; set; } = "";
    public string Path { get; set; } = "";
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public long Size { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class SandboxQuotaDb
{
    public const long Company = -1;
    public const long AgentDefault = 0;

    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public long CompanyId { get; set; }
    /// <summary><see cref="Company"/>, <see cref="AgentDefault"/>, or the agent's user id (its override).</summary>
    public long Subject { get; set; }
    public int? MaxAtOnce { get; set; }
    public decimal? MaxCpu { get; set; }
    public int? MaxMemoryMb { get; set; }
    public decimal? HoursPerMonth { get; set; }
    public decimal? SpendPerMonth { get; set; }
}

public sealed class SandboxDbContext : DbContext
{
    public SandboxDbContext(DbContextOptions<SandboxDbContext> options) : base(options) { }

    public DbSet<SandboxHostDb> SandboxHosts => Set<SandboxHostDb>();
    public DbSet<SandboxTemplateDb> SandboxTemplates => Set<SandboxTemplateDb>();
    public DbSet<SandboxDb> Sandboxes => Set<SandboxDb>();
    public DbSet<SandboxCommandDb> SandboxCommands => Set<SandboxCommandDb>();
    public DbSet<SandboxFileDb> SandboxFiles => Set<SandboxFileDb>();
    public DbSet<SandboxQuotaDb> SandboxQuotas => Set<SandboxQuotaDb>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<SandboxHostDb>().HasIndex(x => x.CompanyId);
        model.Entity<SandboxTemplateDb>().HasIndex(x => x.CompanyId);
        model.Entity<SandboxDb>().HasIndex(x => new { x.CompanyId, x.State });
        model.Entity<SandboxCommandDb>().HasIndex(x => x.SandboxId);
        model.Entity<SandboxFileDb>().HasIndex(x => x.SandboxId);
        model.Entity<SandboxQuotaDb>().HasIndex(x => new { x.CompanyId, x.Subject }).IsUnique();

        // every time here is UTC; saying so makes it leave the server with its zone, or a browser reads it as local time
        var utc = new ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        foreach (var property in model.Model.GetEntityTypes().SelectMany(t => t.GetProperties()))
            if (property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?)) property.SetValueConverter(utc);
    }

    private static readonly SemaphoreSlim SchemaGate = new(1, 1);
    private static bool _schemaReady;

    /// <summary>Columns added after a table's first version: nullable, so adding them leaves every row as it was.</summary>
    private string AddedColumns()
    {
        var table = Model.FindEntityType(typeof(SandboxDb))!;
        var name = table.GetTableName();
        return string.Concat(new[] { nameof(SandboxDb.RecordingState), nameof(SandboxDb.RecordingAskedAt) }
            .Select(p => table.FindProperty(p)!)
            .Select(p => $"ALTER TABLE \"{name}\" ADD COLUMN IF NOT EXISTS \"{p.GetColumnName()}\" {p.GetColumnType()};"));
    }

    /// <summary>Creates the sandbox tables the first time they are needed. Only adds; nothing is changed or dropped.</summary>
    public async Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        if (_schemaReady || !Database.IsRelational()) return;
        await SchemaGate.WaitAsync(ct);
        try
        {
            if (_schemaReady) return;
            var sql = Database.GenerateCreateScript()
                .Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ")
                .Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ")
                .Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ");
            await Database.ExecuteSqlRawAsync(sql.Replace("{", "{{").Replace("}", "}}"), ct);
            // an installation that switched the feature on before recording existed has the table without these
            await Database.ExecuteSqlRawAsync(AddedColumns(), ct);
            _schemaReady = true;
        }
        finally { SchemaGate.Release(); }
    }
}
