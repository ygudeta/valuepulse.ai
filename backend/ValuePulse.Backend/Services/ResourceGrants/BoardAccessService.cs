using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// A dashboard's general access, like a document's: "restricted" (the default: the people and roles it's shared with,
/// or — when nobody restricted it — roles with dashboard access) or shared with the whole company: "view" or "ai"
/// (view + ask PulseIQ). Company-wide dashboards open for everyone in the company, whatever their role, including people
/// who only hold the baseline. Kept apart from the board record so saving a board never resets it.
/// </summary>
public sealed class BoardAccessDoc : ArangoVertex
{
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("boardId")] public string BoardId { get; set; } = "";
    /// <summary>restricted | view | ai</summary>
    [JsonPropertyName("level")] public string Level { get; set; } = "restricted";
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("at")] public DateTime At { get; set; } = DateTime.UtcNow;
}

public sealed class BoardAccessService
{
    public const string Collection = "BoardAccess";
    private static readonly ConcurrentDictionary<long, (Dictionary<string, string> Levels, DateTime At)> Cache = new();
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private static bool _ready;
    private readonly ArangoGraphService _arango;
    private readonly ILogger<BoardAccessService> _log;

    public BoardAccessService(ArangoGraphService arango, ILogger<BoardAccessService> log) { _arango = arango; _log = log; }

    /// <summary>What company-wide access gives, per level.</summary>
    public static IReadOnlyCollection<string> KeysFor(string? level) => level switch
    {
        "view" => new[] { "biBoardDetailsRead" },
        "ai" => new[] { "biBoardDetailsRead", "biBoardAIChat", "biWidgetAIChat" },
        _ => Array.Empty<string>(),
    };

    private async Task EnsureAsync()
    {
        if (_ready) return;
        try { await _arango.CreateCollectionAsync(Collection); }
        catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { }
        _ready = true;
    }

    /// <summary>Company-wide levels of the company's dashboards (only those shared with the company are listed).</summary>
    public async Task<Dictionary<string, string>> LevelsAsync(long companyId)
    {
        if (Cache.TryGetValue(companyId, out var hit) && DateTime.UtcNow - hit.At < Ttl) return hit.Levels;
        try
        {
            await EnsureAsync();
            var rows = await _arango.QueryAsync<BoardAccessDoc>("FOR d IN @@c FILTER d.companyId == @co AND d.level != 'restricted' RETURN d",
                new Dictionary<string, object> { { "@c", Collection }, { "co", companyId } });
            var levels = rows.ToDictionary(r => r.BoardId, r => r.Level);
            Cache[companyId] = (levels, DateTime.UtcNow);
            return levels;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Dashboard general access unavailable for company {Company}", companyId);
            return hit.Levels ?? new Dictionary<string, string>();   // never widen access on failure
        }
    }

    public async Task<string> LevelAsync(long companyId, string boardId) =>
        (await LevelsAsync(companyId)).GetValueOrDefault(boardId) ?? "restricted";

    public async Task SetAsync(long companyId, string boardId, string level, string? by)
    {
        await EnsureAsync();
        var doc = new BoardAccessDoc { Key = $"{companyId}-{boardId}", CompanyId = companyId, BoardId = boardId, Level = level is "view" or "ai" ? level : "restricted", By = by, At = DateTime.UtcNow };
        await _arango.UpsertVertexAsync(Collection, doc.Key, doc);
        Cache.TryRemove(companyId, out _);
    }

    /// <summary>The dashboard's owner (user id), from the board record.</summary>
    public async Task<string?> OwnerAsync(long companyId, string boardId)
    {
        var rows = await _arango.QueryAsync<string?>("FOR b IN Board FILTER b._key == @k AND b.companyId == @co LIMIT 1 RETURN TO_STRING(b.owner.id)",
            new Dictionary<string, object> { { "k", boardId }, { "co", companyId } });
        return rows.FirstOrDefault();
    }
}
