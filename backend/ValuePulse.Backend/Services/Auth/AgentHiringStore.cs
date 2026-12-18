using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.Auth;

/// <summary>What the provider allows a company: null = no limit.</summary>
public sealed record CompanyAgentLimits(int? AgentLimit, decimal? MonthlySpendUsd)
{
    public static readonly CompanyAgentLimits None = new(null, null);
}

/// <summary>A company's own catalog roles and its agent limits.</summary>
public interface IAgentHiringStore
{
    Task<List<CatalogRole>> RolesAsync(long companyId);
    Task SaveRoleAsync(long companyId, CatalogRole role);
    Task DeleteRoleAsync(long companyId, string key);
    Task<CompanyAgentLimits> LimitsAsync(long companyId);
    Task SaveLimitsAsync(long companyId, CompanyAgentLimits limits);
}

public sealed class AgentHiringDoc : ArangoVertex
{
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("role")] public CatalogRole? Role { get; set; }
    [JsonPropertyName("limits")] public CompanyAgentLimits? Limits { get; set; }
}

public sealed class ArangoAgentHiringStore : IAgentHiringStore
{
    private const string Collection = "AgentHiring";
    private static bool _ready;
    private readonly ArangoGraphService _arango;

    public ArangoAgentHiringStore(ArangoGraphService arango) => _arango = arango;

    private async Task EnsureAsync()
    {
        if (_ready) return;
        try { await _arango.CreateCollectionAsync(Collection); }
        catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { } // already there
        _ready = true;
    }

    private async Task<IEnumerable<AgentHiringDoc>> FindAsync(long companyId, string kind)
    {
        await EnsureAsync();
        return await _arango.QueryAsync<AgentHiringDoc>("FOR d IN @@c FILTER d.companyId == @co AND d.kind == @kind RETURN d",
            new Dictionary<string, object> { { "@c", Collection }, { "co", companyId }, { "kind", kind } });
    }

    private async Task SaveAsync(string key, AgentHiringDoc doc)
    {
        await EnsureAsync();
        doc.Key = key;
        await _arango.QueryAsync<object>("UPSERT { _key: @k } INSERT @doc REPLACE @doc IN @@c",
            new Dictionary<string, object> { { "@c", Collection }, { "k", key }, { "doc", doc } });
    }

    public async Task<List<CatalogRole>> RolesAsync(long companyId) =>
        (await FindAsync(companyId, "role")).Where(d => d.Role != null).Select(d => d.Role!).ToList();

    // the company id is part of the key, so one company can never overwrite another's role
    public Task SaveRoleAsync(long companyId, CatalogRole role) =>
        SaveAsync($"c{companyId}_r_{role.Key}", new AgentHiringDoc { CompanyId = companyId, Kind = "role", Role = role });

    public async Task DeleteRoleAsync(long companyId, string key)
    {
        await EnsureAsync();
        await _arango.QueryAsync<object>("FOR d IN @@c FILTER d._key == @k AND d.companyId == @co REMOVE d IN @@c",
            new Dictionary<string, object> { { "@c", Collection }, { "k", $"c{companyId}_r_{key}" }, { "co", companyId } });
    }

    public async Task<CompanyAgentLimits> LimitsAsync(long companyId) =>
        (await FindAsync(companyId, "limits")).FirstOrDefault()?.Limits ?? CompanyAgentLimits.None;

    public Task SaveLimitsAsync(long companyId, CompanyAgentLimits limits) =>
        SaveAsync($"c{companyId}_limits", new AgentHiringDoc { CompanyId = companyId, Kind = "limits", Limits = limits });
}
