using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.Auth;

public interface IAgentProfileStore
{
    /// <summary>The company's agent profiles by account id. Never another company's.</summary>
    Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId);
    /// <summary>Stores the profile, or throws <see cref="DuplicateExternalIdException"/> and stores nothing.</summary>
    Task SaveAsync(AgentProfileDoc profile);
}

/// <summary>Another profile of the same company already holds this external id.</summary>
public sealed class DuplicateExternalIdException : Exception
{
    public DuplicateExternalIdException(Exception? inner = null) : base("That external id is already in use.", inner) { }
}

/// <summary>What an agent can really do: its role plus anything from teams, additional roles and added permissions.</summary>
public interface IAgentAccess
{
    Task<Dictionary<string, List<string>>> ScopesAsync(long userId);
}

public sealed class EffectiveAgentAccess : IAgentAccess
{
    private readonly EffectiveAccessService _access;
    public EffectiveAgentAccess(EffectiveAccessService access) => _access = access;
    public async Task<Dictionary<string, List<string>>> ScopesAsync(long userId) =>
        (await _access.ForUserAsync(userId))?.Scopes() ?? new Dictionary<string, List<string>>();
}

public sealed class ArangoAgentProfileStore : IAgentProfileStore
{
    private const string Collection = "AgentProfiles";
    private static bool _ready, _indexed;
    private readonly ArangoGraphService _arango;

    public ArangoAgentProfileStore(ArangoGraphService arango) => _arango = arango;

    private async Task EnsureAsync()
    {
        if (_ready) return;
        try { await _arango.CreateCollectionAsync(Collection); }
        catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1207) { } // already there
        _ready = true;
    }

    public async Task<Dictionary<long, AgentProfileDoc>> ForCompanyAsync(long companyId)
    {
        await EnsureAsync();
        var rows = await _arango.QueryAsync<AgentProfileDoc>("FOR d IN @@c FILTER d.companyId == @co RETURN d",
            new Dictionary<string, object> { { "@c", Collection }, { "co", companyId } });
        return rows.ToDictionary(r => r.UserId);
    }

    public async Task SaveAsync(AgentProfileDoc profile)
    {
        await EnsureAsync();
        // one external id per company, enforced by the database for every API instance. Sparse: agents without one
        // are left out. If the index can't be made, nothing is saved.
        if (!_indexed)
        {
            await _arango.EnsureUniqueSparseIndexAsync(Collection, "companyId", "externalId");
            _indexed = true;
        }
        profile.Key = $"c{profile.CompanyId}_u{profile.UserId}";
        profile.UpdatedAt = DateTime.UtcNow;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // REPLACE, not a merge: a cleared voice or external id is left out of the document and must not survive
                await _arango.QueryAsync<object>("UPSERT { _key: @k } INSERT @doc REPLACE @doc IN @@c",
                    new Dictionary<string, object> { { "@c", Collection }, { "k", profile.Key }, { "doc", profile } });
                return;
            }
            catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1210) // unique index violated
            {
                throw new DuplicateExternalIdException(ex);
            }
            // write-write conflict: another writer of the same id has not committed yet; asking again gets the answer
            catch (ArangoDBNetStandard.ApiErrorException ex) when (ex.ApiError?.ErrorNum == 1200 && attempt < 8)
            {
                await Task.Delay(25 * attempt);
            }
        }
    }
}
