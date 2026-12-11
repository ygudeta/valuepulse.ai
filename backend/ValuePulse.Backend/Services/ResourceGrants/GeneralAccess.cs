using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.ResourceGrants;

/// <summary>
/// A data product's General access (the Google Drive model): <see cref="Company"/> = everyone whose role allows reading
/// products can open it; <see cref="Restricted"/> = only its owner and the people, teams and roles it's granted to.
/// Grants only ever add access: adding or removing one never changes General access.
/// <para>
/// Migration is lazy: a product saved before this setting existed has none (null) and resolves to what it was —
/// Restricted when it has at least one grant (approved-request grants don't count), Company otherwise — and, while
/// unset, keeps following the company's "closed by default" switch exactly as before. Before the first grant change on
/// such a product the resolved value is written to it (<see cref="Pinned"/>), so the grant change itself can't flip it.
/// </para>
/// </summary>
public static class GeneralAccess
{
    public const string Company = "company";
    public const string Restricted = "restricted";

    /// <summary>Why Company isn't offered for Confidential (and stricter) products.</summary>
    public const string ConfidentialNeedsGrant = "Confidential data needs a grant or approved request.";

    /// <summary>Confidential and Restricted products can't be Company: their data is only given by grant or request.</summary>
    public static bool CompanyAllowed(string? sensitivity) => (sensitivity ?? "").Trim().ToLowerInvariant() is not ("confidential" or "restricted" or "pii");

    /// <summary>
    /// What stays open on a Restricted product to everyone whose role allows it: finding it in lists and search
    /// (name, description, owner, sensitivity) and asking for access. Its docs, semantics and data stay closed.
    /// </summary>
    public static readonly IReadOnlySet<string> DiscoverKeys = new HashSet<string>(StringComparer.Ordinal) { "productsList", "productRequest" };

    /// <summary>"company" | "restricted" | null for anything else.</summary>
    public static string? Normalize(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
    {
        Company or "organization" or "open" => Company,
        Restricted or "closed" => Restricted,
        _ => null,
    };

    /// <summary>The product's General access: its own setting, or for a product that predates it, today's rule.</summary>
    public static string Resolve(string? stored, bool hasRestrictingGrants) =>
        Normalize(stored) ?? (hasRestrictingGrants ? Restricted : Company);

    /// <summary>
    /// The value written to an unset product before its grants change, so the change can't widen or narrow it:
    /// a product in a "closed by default" company with no grants was already closed to roles, so it pins to Restricted.
    /// </summary>
    public static string Pinned(bool hasRestrictingGrants, bool companyClosed) =>
        hasRestrictingGrants || companyClosed ? Restricted : Company;

    /// <summary>
    /// The default for a new product: Confidential, Restricted or a table classified as PII → Restricted; otherwise
    /// the company's access default ("closed" → Restricted, "open" → Company).
    /// </summary>
    public static string DefaultFor(string? sensitivity, bool containsPii, bool companyClosed) =>
        (sensitivity ?? "").Trim().ToLowerInvariant() is "confidential" or "restricted" or "pii" || containsPii || companyClosed
            ? Restricted : Company;

    /// <summary>
    /// The one rule for "does the role alone open this product permission" (no grant needed). Every data path —
    /// product pages, PulseIQ, Explorer, dashboards, search, tables — goes through <see cref="ResourceAccessEvaluator"/>,
    /// which uses this. Owners always get in, and live grants add access on top (checked by the evaluator).
    /// </summary>
    /// <param name="stored">The product's General access (null = never set: legacy rule).</param>
    /// <param name="hasRestrictingGrants">It has grants other than approved-request grants.</param>
    /// <param name="key">The permission asked for.</param>
    /// <param name="hidden">Its labels hide it (restricted audience or Restricted sensitivity).</param>
    /// <param name="confidential">Confidential sensitivity: its data needs a grant or an approved request.</param>
    /// <param name="companyClosed">The company is "closed by default" (only matters while General access is unset).</param>
    /// <param name="managesAccess">The caller manages access to products (stewards keep what labels close, to find and grant it).</param>
    public static bool OpenByRole(string? stored, bool hasRestrictingGrants, string key, bool hidden, bool confidential, bool companyClosed, bool managesAccess)
    {
        if (Resolve(stored, hasRestrictingGrants) == Restricted)
            // everyone with the role may find it and ask; access managers may also read its docs (details, semantics,
            // lineage, glossary, ontology) to manage it — never its data, preview or queries
            return (DiscoverKeys.Contains(key) && (!hidden || managesAccess))
                   || (managesAccess && ResourceAccessEvaluator.ProductDocsKeys.Contains(key));
        var closed = hidden
                     || (confidential && !ResourceAccessEvaluator.ProductDocsKeys.Contains(key))
                     || (Normalize(stored) == null && companyClosed);
        return !closed || managesAccess;
    }
}

/// <summary>Reads, pins and changes a product's General access (with an audit event for every change).</summary>
public sealed class GeneralAccessService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _current;
    private readonly GovernanceSettingsService? _settings;
    private readonly AccessEventLog? _events;
    private readonly IServiceProvider? _services;

    public GeneralAccessService(AppDbContext db, ICurrentUserContext current, GovernanceSettingsService? settings = null, AccessEventLog? events = null, IServiceProvider? services = null)
    {
        _db = db;
        _current = current;
        _settings = settings;
        _events = events;
        _services = services;
    }

    public async Task<bool> CompanyClosedAsync() =>
        _settings != null && _current.CompanyId > 0 && (await _settings.GetAsync(_current.CompanyId).ConfigureAwait(false)).AccessDefault == "closed";

    private Task<bool> HasRestrictingGrantsAsync(long productId, CancellationToken ct)
    {
        var id = productId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return _db.ResourceGrants.AsNoTracking().AnyAsync(g => g.CompanyId == _current.CompanyId && g.ResourceKind == ResourceGrantKinds.Product
                                                                && g.ResourceId == id && g.Source != "request", ct);
    }

    /// <summary>The product's General access and whether it was set explicitly (false = resolved by the legacy rule).</summary>
    public async Task<(string Value, bool Explicit)?> GetAsync(long productId, CancellationToken ct = default)
    {
        var stored = await _db.Products.AsNoTracking().Where(p => p.Id == productId && p.CompanyId == _current.CompanyId)
            .Select(p => new { p.GeneralAccess, p.Sensitivity }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (stored == null) return null;
        // Confidential and stricter: its data needs a grant or request whatever the setting, so it reads as Restricted
        // (a stored "company" on such a product is left as it is; the labels already close its data)
        var explicitValue = GeneralAccess.Normalize(stored.GeneralAccess);
        if (!GeneralAccess.CompanyAllowed(stored.Sensitivity)) return (GeneralAccess.Restricted, explicitValue != null);
        if (explicitValue is { } v) return (v, true);
        var restricting = await HasRestrictingGrantsAsync(productId, ct).ConfigureAwait(false);
        // an unset product in a closed company with no grants is closed to roles: show it as Restricted
        return (GeneralAccess.Pinned(restricting, await CompanyClosedAsync().ConfigureAwait(false)), false);
    }

    /// <summary>
    /// Writes the resolved value onto a product that has none, before its grants change (so adding the first grant
    /// or removing the last one can't change who can open it). No-op once set.
    /// </summary>
    public async Task PinAsync(long productId, CancellationToken ct = default)
    {
        var p = await _db.Products.FirstOrDefaultAsync(x => x.Id == productId && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
        if (p == null || GeneralAccess.Normalize(p.GeneralAccess) != null) return;
        var restricting = await HasRestrictingGrantsAsync(productId, ct).ConfigureAwait(false);
        p.GeneralAccess = GeneralAccess.Pinned(restricting, await CompanyClosedAsync().ConfigureAwait(false));
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Changes it (the caller checked the permission) and records actor, product, old → new in the audit log.</summary>
    public async Task<string?> SetAsync(long productId, string value, CancellationToken ct = default)
    {
        var next = GeneralAccess.Normalize(value) ?? throw new ArgumentException("General access is company or restricted.");
        var before = await GetAsync(productId, ct).ConfigureAwait(false);
        if (before == null) return null;
        var p = await _db.Products.FirstAsync(x => x.Id == productId && x.CompanyId == _current.CompanyId, ct).ConfigureAwait(false);
        if (next == GeneralAccess.Company && !GeneralAccess.CompanyAllowed(p.Sensitivity))
            throw new InvalidOperationException(GeneralAccess.ConfidentialNeedsGrant);
        p.GeneralAccess = next;
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        if (before.Value.Value != next || !before.Value.Explicit)
            if (_events != null)
                await _events.WriteAsync(_current.CompanyId, ResourceGrantKinds.Product, productId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    _current.UserId, "generalAccess.change", true, "change", null,
                    $"General access: {Label(before.Value.Value)} → {Label(next)} ({p.Name})", collapse: false, ct: ct).ConfigureAwait(false);
        return next;
    }

    private static string Label(string v) => v == GeneralAccess.Restricted ? "Restricted" : "Company";

    /// <summary>Any column of these tables (catalog keys) classified as PII. Best effort: false when the catalog is unavailable.</summary>
    public async Task<bool> TablesHavePiiAsync(IEnumerable<string> tableKeys, CancellationToken ct = default)
    {
        var keys = tableKeys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? k[6..] : k).Distinct().ToList();
        if (keys.Count == 0 || _services == null) return false;
        try
        {
            var arango = _services.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
            var rows = await arango.QueryAsync<int>(@"
                FOR k IN @keys
                    LET t = DOCUMENT(CONCAT('Table/', k))
                    FILTER t != null
                    FOR c IN 1..1 OUTBOUND t HasColumn
                        FILTER c.isPII == true OR c.classification.categoryKey == 'pii' OR 'PII' IN (c.classification.regulations || [])
                        LIMIT 1
                        RETURN 1",
                new Dictionary<string, object> { { "keys", keys } }).ConfigureAwait(false);
            return rows.Count > 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine("General access: PII check unavailable: " + ex.Message);
            return false;
        }
    }

    /// <summary>The default General access for a new product built on these tables (asset) or asset products (360).</summary>
    public async Task<(string Value, string Reason)> DefaultForAsync(string? sensitivity, IEnumerable<string>? tableKeys, IEnumerable<long>? assetIds, CancellationToken ct = default)
    {
        var s = (sensitivity ?? "").Trim().ToLowerInvariant();
        if (s is "confidential" or "restricted" or "pii") return (GeneralAccess.Restricted, "sensitivity");
        var tables = (tableKeys ?? Enumerable.Empty<string>()).ToList();
        var ids = (assetIds ?? Enumerable.Empty<long>()).ToList();
        if (ids.Count > 0)
            tables.AddRange(await _db.Products.AsNoTracking().Where(p => p.CompanyId == _current.CompanyId && ids.Contains(p.Id) && p.RepositoryId != null)
                .Select(p => p.RepositoryId!).ToListAsync(ct).ConfigureAwait(false));
        if (await TablesHavePiiAsync(tables, ct).ConfigureAwait(false)) return (GeneralAccess.Restricted, "pii");
        var closed = await CompanyClosedAsync().ConfigureAwait(false);
        return (GeneralAccess.DefaultFor(s, false, closed), closed ? "company" : "default");
    }
}
